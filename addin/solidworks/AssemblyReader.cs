using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// Reads the open assembly: every part once, and where each copy of it goes. Like PartReader, it only reads. It
    /// does not load, open, or resolve a component that SolidWorks has not loaded.
    /// </summary>
    public sealed class AssemblyReader
    {
        private readonly ISldWorks _app;
        private readonly IModelDoc2 _doc;
        private readonly ExportContext _ctx = new ExportContext();
        private readonly AssemblyBuilder _assembly = new AssemblyBuilder();

        public AssemblyReader(ISldWorks app, IModelDoc2 doc)
        {
            _app = app;
            _doc = doc;
        }

        public ExportContext Context { get { return _ctx; } }

        public JObj Read()
        {
            PartReader reader = new PartReader(_app, _doc);
            string configuration = reader.Configuration();
            JArr occurrences = Components(_doc, "");
            foreach (string warning in reader.Context.Warnings) _ctx.Warn(warning);
            return ModelBuilder.Root(_app.RevisionNumber(), _doc.GetTitle(), configuration, reader.DocumentUnits(),
                new JArr(), new JArr(), new JArr(), _ctx.Warnings).Add("assembly", _assembly.Build(occurrences));
        }

        /// <summary>
        /// The components directly in one assembly. A subassembly is read from its own document, so that every place counts
        /// from the assembly that holds the component.
        /// </summary>
        private JArr Components(IModelDoc2 doc, string where)
        {
            CallLog.Step("components of " + (where == "" ? "the assembly" : where));
            _assembly.LeaveOut(PartReader.ReadTree(doc, new List<IFeature>()), where);
            JArr placed = new JArr();
            IEnumerable components = ((IAssemblyDoc)doc).GetComponents(true) as IEnumerable;
            if (components == null) return placed;
            foreach (IComponent2 component in components)
            {
                string name = "a component";
                try
                {
                    name = component.Name2;
                    CallLog.Step("component " + where + name);
                    placed.Add(Component(component, name, where));
                }
                catch (InvalidOperationException ex) { _assembly.Refuse(where + name, ex.Message); }
                catch (Exception ex)
                {
                    if (BusyFilter.IsGone(ex)) throw;
                    _assembly.Refuse(where + name, "could not be read: " + ex.Message);
                }
            }
            return placed;
        }

        private JObj Component(IComponent2 component, string name, string where)
        {
            if (component.IsSuppressed()) return AssemblyBuilder.Suppressed(name);
            if (component.IsEnvelope()) throw new InvalidOperationException("it is an envelope, which only helps to build the assembly");
            IModelDoc2 doc = component.GetModelDoc2() as IModelDoc2;
            if (doc == null) throw new InvalidOperationException("SolidWorks has not fully loaded it. Resolve it in SolidWorks and export again");
            string active = doc.ConfigurationManager.ActiveConfiguration.Name, used = component.ReferencedConfiguration;
            if (!string.IsNullOrEmpty(used) && used != active)
                throw new InvalidOperationException("the assembly uses its configuration " + used + ", but " + active + " is the active one, and only that can be read");
            ComponentData c = new ComponentData
            {
                Name = name, Hidden = component.IsHidden(false), Fixed = component.IsFixed(), Transform = (double[])component.Transform2.ArrayData
            };
            int type = doc.GetType();
            if (type == (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                if (component.Solving == (int)swComponentSolvingOption_e.swComponentFlexibleSolving)
                    throw new InvalidOperationException("it is a flexible subassembly, whose parts can be at other places than in its own file");
                return AssemblyBuilder.Placed(c, null, Components(doc, where + name + "/"));
            }
            if (type != (int)swDocumentTypes_e.swDocPART) throw new InvalidOperationException("it is neither a part nor an assembly");
            string file = component.GetPathName(), title = Path.GetFileNameWithoutExtension(file);
            return AssemblyBuilder.Placed(c, _assembly.Document(file, title, active, delegate { return new PartReader(_app, doc).Read(); }), null);
        }
    }
}
