using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// The SolidWorks add-in: one button that exports the open part. SolidWorks finds this class by its GUID, which
    /// scripts/install.ps1 registers.
    /// </summary>
    [ComVisible(true)]
    [Guid(ClassId)]
    [ProgId("Dutchman.ExportSolidWorks")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class AddIn : ISwAddin
    {
        public const string ClassId = "3f7b9c52-6e0d-4a7e-9b43-1d5c8e2fa604";
        private const string Title = "Export to SolidCraft";
        private const string TabName = "Dutchman";
        /// <summary>The number of our command group. SolidWorks keeps the groups of different add-ins apart.</summary>
        private const int GroupId = 1;

        private ISldWorks _app;
        private ICommandManager _commands;

        // ---- what SolidWorks calls ----

        public bool ConnectToSW(object app, int cookie)
        {
            try
            {
                _app = (ISldWorks)app;
                _app.SetAddinCallbackInfo2(0, this, cookie);
                _commands = _app.GetCommandManager(cookie);
                AddButton();
                return true;
            }
            catch (Exception ex)
            {
                Log("the add-in could not start: " + ex);
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            try { if (_commands != null) _commands.RemoveCommandGroup2(GroupId, true); }
            catch (Exception ex) { Log("the button could not be removed: " + ex); }
            _commands = null;
            _app = null;
            LetGo();
            return true;
        }

        /// <summary>SolidWorks calls this by its name when the button is pressed.</summary>
        public void OnExport()
        {
            try { Export(); }
            catch (Exception ex)
            {
                Log("export failed: " + ex);
                MessageBox.Show("The export failed: " + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { LetGo(); }
        }

        /// <summary>SolidWorks calls this by its name to know whether the button can be pressed: 1 for yes, 0 for no.</summary>
        public int CanExport()
        {
            IModelDoc2 doc = _app == null ? null : _app.ActiveDoc as IModelDoc2;
            return doc != null && Reader.Reads(doc.GetType()) ? 1 : 0;
        }

        // ---- the button ----

        private void AddButton()
        {
            int errors = 0;
            // "Ignore the previous version", so that an update of the add-in shows its own button.
            ICommandGroup group = _commands.CreateCommandGroup2(GroupId, TabName, Title, Title, -1, true, ref errors);
            if (group == null) throw new InvalidOperationException("SolidWorks made no command group (" + errors + ")");
            string[] icons = Icons.Write();
            group.IconList = icons;
            group.MainIconList = icons;
            int index = group.AddCommandItem2(Title, -1, "Export this part or assembly as a SolidCraft design", Title, 0, "OnExport", "CanExport", 0,
                (int)(swCommandItemType_e.swMenuItem | swCommandItemType_e.swToolbarItem));
            group.HasMenu = true;
            group.HasToolbar = true;
            group.Activate();
            try { AddTab(group.get_CommandID(index)); }
            // The menu and the toolbar still have the button.
            catch (Exception ex) { Log("the button has no tab of its own: " + ex); }
        }

        private void AddTab(int command)
        {
            foreach (int type in Reader.Types)
            {
                ICommandTab tab = _commands.GetCommandTab(type, TabName);
                // A tab from an earlier start can hold an old command number.
                if (tab != null) _commands.RemoveCommandTab((CommandTab)tab);
                tab = _commands.AddCommandTab(type, TabName);
                if (tab != null) tab.AddCommandTabBox().AddCommands(new[] { command }, new[] { (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow });
            }
        }

        // ---- the export ----

        private void Export()
        {
            IModelDoc2 doc = _app.ActiveDoc as IModelDoc2;
            if (doc == null || !Reader.Reads(doc.GetType()))
            {
                MessageBox.Show("Open a part or an assembly first.", Title);
                return;
            }
            string chosen;
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = Title;
                dialog.Filter = "SolidCraft design (*.sc)|*.sc";
                dialog.FileName = Path.GetFileNameWithoutExtension(doc.GetTitle()) + ".sc";
                // An existing file is never replaced: the export takes the next free name.
                dialog.OverwritePrompt = false;
                if (dialog.ShowDialog() != DialogResult.OK) return;
                chosen = dialog.FileName;
            }
            ExportResult result = new ExportResult();
            using (ProgressWindow progress = new ProgressWindow(Title))
            {
                CallLog.Shown = progress.Show;
                try
                {
                    string script = DesignFiles.FreeScriptPath(chosen);
                    result.ModelPath = script.Substring(0, script.Length - ".solidcraft.json".Length) + ".model.json";
                    WriteModel(doc, result);
                    ModuleProgram.Finish(result, Path.GetDirectoryName(typeof(AddIn).Assembly.Location), progress.Show);
                }
                finally { CallLog.Shown = null; }
            }
            MessageBox.Show(result.Summary(), Title, MessageBoxButtons.OK, result.Matches == false ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        // Kept out of the caller, so that nothing it read is still in use when LetGo runs.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void WriteModel(IModelDoc2 doc, ExportResult result)
        {
            ExportContext context;
            JObj model = Reader.Read(_app, doc, out context);
            File.WriteAllText(result.ModelPath, Json.Write(model, true) + "\n", new UTF8Encoding(false));
            foreach (string warning in context.Warnings) result.Messages.Add(warning);
        }

        /// <summary>Let go of every SolidWorks object that was read, so that SolidWorks can close its documents.</summary>
        private static void LetGo()
        {
            for (int i = 0; i < 2; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        private static void Log(string message)
        {
            try
            {
                string folder = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Dutchman");
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "export-solidworks.log"), DateTime.Now.ToString("o") + " " + message + System.Environment.NewLine);
            }
            catch (Exception) { } // a log that cannot be written must not stop SolidWorks
        }
    }
}
