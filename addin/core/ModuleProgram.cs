using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Dutchman.Export
{
    /// <summary>What an export wrote and what it has to say about it.</summary>
    public sealed class ExportResult
    {
        public string ModelPath, ScriptPath, DesignPath;
        /// <summary>Whether the bodies in SolidCraft are the same as in SolidWorks. Null when that was not checked.</summary>
        public bool? Matches;
        public readonly List<string> Messages = new List<string>();

        /// <summary>What a person needs to know: first the outcome, then the files, then what was left out.</summary>
        public string Summary()
        {
            StringBuilder s = new StringBuilder();
            if (DesignPath != null) s.Append("Open this design in SolidCraft: " + DesignPath + "\n");
            else s.Append("There is no SolidCraft design yet.\n");
            if (Matches == true) s.Append("Checked in SolidCraft: every body has the same volume, area, and center.\n");
            if (Matches == false) s.Append("Checked in SolidCraft: the bodies do NOT match. Do not use the design without checking it.\n");
            s.Append("\nModel: " + ModelPath + "\n");
            if (ScriptPath != null) s.Append("Script: " + ScriptPath + "\n");
            const int most = 20;
            for (int i = 0; i < Messages.Count && i < most; i++) s.Append("\n" + Messages[i]);
            if (Messages.Count > most) s.Append("\n... and " + (Messages.Count - most) + " more. The model lists every feature that was left out.");
            return s.ToString();
        }
    }

    /// <summary>Runs the module program and SolidCraft on a model that was written.</summary>
    public static class ModuleProgram
    {
        public const string Name = "dutchman-export-solidworks";

        /// <summary>The script, the check, and the design for result.ModelPath. A step that fails is told in the messages.</summary>
        /// <param name="folder">Where the add-in is. The program is looked for there after the environment variable and before PATH.</param>
        public static void Finish(ExportResult result, string folder, Action<string> step)
        {
            string program = Find("DUTCHMAN_EXPORT_SOLIDWORKS", folder, Name);
            if (program == null)
            {
                result.Messages.Add(Name + " was not found, so only the model was written. Install the add-in again, or set DUTCHMAN_EXPORT_SOLIDWORKS to its full path.");
                return;
            }
            step("Writing the SolidCraft script");
            string basePath = result.ModelPath.Substring(0, result.ModelPath.Length - ".model.json".Length), script = basePath + ".solidcraft.json", printed, errors;
            if (Run(program, new[] { "emit", result.ModelPath, "-o", script }, 120000, out printed, out errors) != 0)
            {
                result.Messages.Add("The script could not be written: " + LastLine(errors));
                return;
            }
            result.ScriptPath = script;
            foreach (string line in errors.Split('\n')) if (line.Trim().Length > 0) result.Messages.Add(line.Trim());

            step("Looking for SolidCraft");
            string problem, cli = FindSolidCraft(out problem);
            if (cli == null) { result.Messages.Add(problem); return; }
            step("Building the design in SolidCraft");
            string design = DesignFiles.FreeDesignPath(basePath);
            if (Run(program, new[] { "build", script, "-o", design, "--solidcraft-cli", cli }, 600000, out printed, out errors) != 0 || !File.Exists(design))
            {
                result.Messages.Add("SolidCraft could not build the design: " + LastLine(errors));
                return;
            }
            result.DesignPath = design;
            step("Comparing the bodies");
            result.Matches = Run(program, new[] { "validate", result.ModelPath, script, "--solidcraft-cli", cli }, 600000, out printed, out errors) == 0;
        }

        /// <summary>The solidcraft-cli that SOLIDCRAFT_CLI names, otherwise the newest one that is found. Null with the reason when none can be used.</summary>
        private static string FindSolidCraft(out string problem)
        {
            List<string> paths = new List<string>();
            string named = Environment.GetEnvironmentVariable("SOLIDCRAFT_CLI");
            if (!string.IsNullOrEmpty(named) && File.Exists(named)) paths.Add(named);
            else
            {
                string onPath = Find(null, null, "solidcraft-cli");
                if (onPath != null) paths.Add(onPath);
                paths.AddRange(DesignFiles.InstalledClis(new[]
                {
                    Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
                }));
            }
            problem = "SolidCraft was not found. Install it and export again, or set SOLIDCRAFT_CLI to the full path of solidcraft-cli.exe.";
            List<string> usable = new List<string>();
            List<Version> versions = new List<Version>();
            foreach (string path in paths)
            {
                string printed, errors, why;
                try { why = DesignFiles.StartProblem(Run(path, new[] { "--version" }, 30000, out printed, out errors)); }
                catch (Win32Exception ex) { why = "SolidCraft did not start: " + ex.Message; printed = ""; }
                Version version = DesignFiles.ParseVersion(printed);
                why = why ?? DesignFiles.VersionProblem(version);
                if (why != null) { problem = why; continue; }
                usable.Add(path);
                versions.Add(version);
            }
            if (usable.Count == 0) return null;
            return usable[Math.Max(0, DesignFiles.Newest(versions))];
        }

        private static string Find(string variable, string folder, string name)
        {
            string named = variable == null ? null : Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrEmpty(named) && File.Exists(named)) return named;
            List<string> folders = new List<string>();
            if (folder != null) folders.Add(folder);
            folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            foreach (string f in folders)
                foreach (string file in new[] { name + ".exe", name })
                {
                    try
                    {
                        string path = Path.Combine(f.Trim().Trim('"'), file);
                        if (f.Trim().Length > 0 && File.Exists(path)) return path;
                    }
                    catch (ArgumentException) { } // an entry of PATH that is not a path
                }
            return null;
        }

        private static string LastLine(string errors)
        {
            string[] lines = errors.Trim().Split('\n');
            string last = lines[lines.Length - 1].Trim();
            return last.Length > 0 ? last : "it gave no reason";
        }

        /// <summary>One argument, quoted the way Windows programs split their command line.</summary>
        public static string Quote(string argument)
        {
            StringBuilder s = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in argument)
            {
                if (c == '\\') { slashes++; continue; }
                // Backslashes count double only in front of a quote.
                s.Append('\\', c == '"' ? 2 * slashes + 1 : slashes);
                slashes = 0;
                s.Append(c);
            }
            return s.Append('\\', 2 * slashes).Append('"').ToString();
        }

        private static int Run(string program, string[] arguments, int timeoutMs, out string printed, out string errors)
        {
            ProcessStartInfo info = new ProcessStartInfo(program, string.Join(" ", Array.ConvertAll<string, string>(arguments, Quote)))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
            };
            StringBuilder o = new StringBuilder(), e = new StringBuilder();
            using (Process p = new Process { StartInfo = info })
            {
                p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs d) { if (d.Data != null) lock (o) o.AppendLine(d.Data); };
                p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs d) { if (d.Data != null) lock (e) e.AppendLine(d.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                bool ended = p.WaitForExit(timeoutMs);
                if (ended) p.WaitForExit(); // for the last lines
                else try { p.Kill(); } catch (InvalidOperationException) { }
                lock (o) printed = o.ToString();
                lock (e) errors = ended ? e.ToString() : "it took too long and was stopped";
                return ended ? p.ExitCode : 124;
            }
        }
    }
}
