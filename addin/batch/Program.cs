using System;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// Attaches to the SolidWorks that is already running and writes the open part's or assembly's model.
    ///   dutchman-export-solidworks-batch.exe OUT-BASE [LOG]
    /// writes OUT-BASE.model.json, or the next free name. LOG, when given, gets each step before it is taken.
    /// It never starts or quits SolidWorks, never opens, changes, saves, or closes a document, and never replaces a file.
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length != 1 && args.Length != 2)
            {
                Console.Error.WriteLine("usage: dutchman-export-solidworks-batch OUT-BASE [LOG]");
                return 2;
            }
            if (args.Length == 2) CallLog.Open(args[1]);
            using (new BusyFilter()) return Export(args[0]);
        }

        private static int Export(string outBase)
        {
            try
            {
                ISldWorks app = RunningSolidWorks.Attach();
                Console.WriteLine("solidworks " + app.RevisionNumber());
                IModelDoc2 doc = (IModelDoc2)app.ActiveDoc;
                if (doc == null || !Reader.Reads(doc.GetType()))
                {
                    Console.Error.WriteLine("error: open a part or an assembly in SolidWorks first");
                    return 4;
                }
                ExportContext context;
                JObj model = Reader.Read(app, doc, out context);
                string script = DesignFiles.FreeScriptPath(Path.GetFullPath(outBase));
                string path = script.Substring(0, script.Length - ".solidcraft.json".Length) + ".model.json";
                File.WriteAllText(path, Json.Write(model, true) + "\n", new UTF8Encoding(false));
                // Only the file's name, so this output can go in a pull request as it is.
                Console.WriteLine("model " + Path.GetFileName(path));
                Console.WriteLine("features " + ((JArr)model.Get("timeline")).Count);
                Console.WriteLine("parameters " + ((JArr)model.Get("parameters")).Count);
                foreach (string item in context.NotFeatures) Console.WriteLine("not a feature " + item);
                foreach (string warning in context.Warnings) Console.WriteLine("warning " + warning);
                return 0;
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return 3;
            }
            catch (Exception ex)
            {
                if (BusyFilter.IsGone(ex))
                {
                    Console.Error.WriteLine("error: SolidWorks went away while the part was read");
                    return 5;
                }
                Console.Error.WriteLine("error: " + ex);
                return 1;
            }
        }
    }
}
