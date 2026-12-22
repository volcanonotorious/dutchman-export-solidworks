using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Dutchman.Export.Sw;

namespace Dutchman.Export.Record
{
    /// <summary>
    ///   record.exe REDIST --api OUT.txt               the API's members and constants; SolidWorks is not touched
    ///   record.exe REDIST OUT-DIR                     the document that is open in front
    ///   record.exe REDIST OUT-DIR FILE [FILE ...]     these files, each opened read-only and closed again
    /// It stops at the first sign that SolidWorks went away. record-log.txt in OUT-DIR says what was asked last.
    /// REDIST is SolidWorks' api\redist folder. A recording that exists is never replaced; that file is passed over.
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("usage: record REDIST (--api OUT.txt | OUT-DIR [FILE ...])"); return 2; }
            Assembly api = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "SolidWorks.Interop.sldworks.dll"));
            Assembly constants = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "SolidWorks.Interop.swconst.dll"));
            if (args[1] == "--api")
            {
                if (args.Length != 3) return 2;
                File.WriteAllText(args[2], Members(api, constants), new UTF8Encoding(false));
                return 0;
            }
            Directory.CreateDirectory(args[1]);
            CallLog.Open(Path.Combine(args[1], "record-log.txt"));
            using (new BusyFilter()) return RecordAll(api, constants, args);
        }

        private static int RecordAll(Assembly api, Assembly constants, string[] args)
        {
            object app;
            CallLog.Step("attach");
            try { app = Marshal.GetActiveObject("SldWorks.Application"); }
            catch (COMException ex) { Console.Error.WriteLine("error: no running SolidWorks was found: " + ex.Message); return 3; }
            Recorder recorder = new Recorder(api, constants, app);
            int failed = 0;
            try
            {
                if (args.Length == 2)
                {
                    object doc = recorder.Get(app, "ISldWorks", "ActiveDoc");
                    if (doc == null) { Console.Error.WriteLine("error: no document is open"); return 4; }
                    failed += Record(args[1], (string)recorder.Get(doc, "IModelDoc2", "GetTitle"), delegate { return recorder.Document(doc); });
                }
                foreach (string file in args.Skip(2))
                    failed += Record(args[1], Path.GetFileName(file), delegate { return recorder.File(Path.GetFullPath(file)); });
            }
            catch (Exception ex)
            {
                if (!(ex is SolidWorksGoneException) && !BusyFilter.IsGone(ex)) throw;
                CallLog.Step("STOPPED: " + Recorder.Clean(ex.Message));
                Console.Error.WriteLine("error: " + Recorder.Clean(ex.Message));
                return 5;
            }
            return failed == 0 ? 0 : 1;
        }

        private static int Record(string dir, string name, Func<JObj> read)
        {
            string path = Path.Combine(dir, Regex.Replace(name, @"[^\w.-]", "_") + ".recording.json");
            if (File.Exists(path)) { Console.WriteLine("already recorded " + name); return 0; }
            CallLog.Step("==== " + name);
            try
            {
                File.WriteAllText(path, Json.Write(read(), true) + "\n", new UTF8Encoding(false));
                Console.WriteLine("recorded " + name);
                return 0;
            }
            catch (Exception ex)
            {
                if (ex is SolidWorksGoneException || BusyFilter.IsGone(ex)) throw;
                Console.Error.WriteLine("error: " + name + ": " + Recorder.Clean(ex.Message));
                return 1;
            }
        }

        private static string Members(Assembly api, Assembly constants)
        {
            StringBuilder text = new StringBuilder();
            foreach (Type t in api.GetExportedTypes().Where(t => t.IsInterface && Regex.IsMatch(t.Name, "^I[A-Z]")).OrderBy(t => t.Name))
            {
                text.Append(t.Name).Append('\n');
                foreach (MethodInfo m in t.GetMethods())
                    text.Append("  ").Append(m.ReturnType.Name).Append(' ').Append(m.Name).Append('(')
                        .Append(string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name).ToArray())).Append(")\n");
            }
            foreach (Type t in constants.GetExportedTypes().Where(t => t.IsEnum).OrderBy(t => t.Name))
                text.Append(t.Name).Append(": ").Append(string.Join(", ", Enum.GetNames(t).Select(n => n + "=" + Convert.ToInt32(Enum.Parse(t, n))).ToArray())).Append('\n');
            return text.ToString();
        }
    }
}
