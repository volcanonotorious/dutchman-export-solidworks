using System;
using System.Collections;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// Reads the open part through SolidWorks' typed API into the neutral model. It only reads: it never edits,
    /// saves, or closes the document. Reading what a feature picked makes SolidWorks roll the part back and forward again.
    /// </summary>
    public sealed class PartReader
    {
        private readonly ISldWorks _app;
        private readonly IModelDoc2 _doc;
        private readonly ExportContext _ctx = new ExportContext();

        public PartReader(ISldWorks app, IModelDoc2 doc)
        {
            _app = app;
            _doc = doc;
        }

        public ExportContext Context { get { return _ctx; } }

        public JObj Read()
        {
            CallLog.Step("configuration");
            string configuration = Configuration();
            List<IFeature> features = new List<IFeature>();
            List<TreeItem> tree = ReadTree(_doc, features);
            ReadDefinitions(tree, features);
            JArr timeline = Timeline.Build(tree, configuration, _ctx);
            JArr parameters = new JArr();
            CallLog.Step("equations");
            ReadGlobalVariables(parameters);
            ReadDimensions(features, parameters);
            CallLog.Step("units and title");
            return ModelBuilder.Root(_app.RevisionNumber(), _doc.GetTitle(), configuration, DocumentUnits(),
                parameters, timeline, Bodies(), _ctx.Warnings);
        }

        public string Configuration()
        {
            string name = _doc.ConfigurationManager.ActiveConfiguration.Name;
            int count = _doc.GetConfigurationCount();
            if (count > 1) _ctx.Warn("there are " + count + " configurations; only the active one, " + name + ", is exported");
            return name;
        }

        // ---- feature tree ----

        /// <summary>The tree in order. Every feature found, children included, is also added to features.</summary>
        public static List<TreeItem> ReadTree(IModelDoc2 doc, List<IFeature> features)
        {
            List<TreeItem> tree = new List<TreeItem>();
            for (IFeature f = (IFeature)doc.FirstFeature(); f != null; f = (IFeature)f.GetNextFeature())
            {
                TreeItem item = ReadItem(f);
                for (IFeature sub = (IFeature)f.GetFirstSubFeature(); sub != null; sub = (IFeature)sub.GetNextSubFeature())
                {
                    item.Children.Add(ReadItem(sub));
                    features.Add(sub);
                }
                tree.Add(item);
                features.Add(f);
            }
            return tree;
        }

        /// <summary>
        /// What defines each feature. This comes after the whole tree is read, because reading what a feature picked rolls
        /// the part back for a moment, and the tree with it.
        /// </summary>
        private void ReadDefinitions(List<TreeItem> tree, List<IFeature> features)
        {
            FeatureReader reader = new FeatureReader(_doc);
            int next = 0;
            foreach (TreeItem item in tree)
            {
                // ReadTree adds a feature's children before the feature itself.
                foreach (TreeItem child in item.Children) ReadDefinition(reader, child, features[next++]);
                ReadDefinition(reader, item, features[next++]);
            }
        }

        private static void ReadDefinition(FeatureReader reader, TreeItem item, IFeature f)
        {
            // A suppressed feature, or one after the rollback bar, is not part of the shape.
            if (item.Problem != null || item.Suppressed || item.RolledBack) return;
            CallLog.Step("definition of " + item.Name);
            try { item.Data = reader.Read(f, item.Type); }
            catch (Exception ex)
            {
                if (BusyFilter.IsGone(ex)) throw;
                item.Problem = ex.Message;
            }
        }

        // ---- bodies ----

        /// <summary>Every solid body with its volume, area, and center, so that the rebuilt part can be checked.</summary>
        private JArr Bodies()
        {
            CallLog.Step("bodies");
            JArr bodies = new JArr();
            IEnumerable found = ((IPartDoc)_doc).GetBodies2((int)swBodyType_e.swSolidBody, false) as IEnumerable;
            if (found != null) foreach (IBody2 body in found) bodies.Add(ModelBuilder.Body(body.Name, (double[])body.GetMassProperties(1)));
            return bodies;
        }

        /// <summary>One feature as plain values. A feature that cannot be read is still listed, with the reason.</summary>
        private static TreeItem ReadItem(IFeature f)
        {
            TreeItem item = new TreeItem();
            try
            {
                item.Name = f.Name;
                CallLog.Step("feature " + item.Name);
                item.Type = Timeline.TypeName(f.GetTypeName2(), delegate { return f.GetTypeName(); });
                item.Id = f.GetID();
                item.RolledBack = f.IsRolledBack();
                item.Suppressed = First<bool>(f.IsSuppressed2((int)swInConfigurationOpts_e.swThisConfiguration, null), "IsSuppressed2");
            }
            catch (Exception ex)
            {
                if (BusyFilter.IsGone(ex)) throw;
                item.Problem = ex.Message;
            }
            return item;
        }

        /// <summary>The first value of an array the API returned as a plain object.</summary>
        private static T First<T>(object returned, string member)
        {
            IList list = returned as IList;
            if (list == null || list.Count == 0 || !(list[0] is T))
                throw new InvalidOperationException(member + " gave no usable value");
            return (T)list[0];
        }

        // ---- parameters ----

        private void ReadGlobalVariables(JArr parameters)
        {
            IEquationMgr equations = _doc.GetEquationMgr();
            if (equations == null) { _ctx.Warn("equations could not be read"); return; }
            int count = equations.GetCount();
            for (int i = 0; i < count; i++)
            {
                string equation = equations.get_Equation(i);
                string target = Parameters.EquationTarget(equation) ?? "equation " + (i + 1);
                if (!equations.get_GlobalVariable(i))
                {
                    _ctx.Warn(target + ": set by an equation; only its current value is exported");
                    continue;
                }
                if (equations.get_Suppression(i)) { _ctx.Warn("global variable " + target + ": left out: it is suppressed"); continue; }
                string why;
                JObj parameter = Parameters.GlobalVariable(equation, out why);
                if (parameter != null) parameters.Add(parameter);
                else _ctx.Warn("global variable " + target + ": left out: " + why);
            }
        }

        private void ReadDimensions(List<IFeature> features, JArr parameters)
        {
            HashSet<string> seen = new HashSet<string>();
            foreach (IFeature f in features)
            {
                CallLog.Step("dimensions of " + f.Name);
                IDisplayDimension shown = (IDisplayDimension)f.GetFirstDisplayDimension();
                while (shown != null)
                {
                    ReadDimension(shown, seen, parameters);
                    shown = (IDisplayDimension)f.GetNextDisplayDimension(shown);
                }
            }
        }

        private void ReadDimension(IDisplayDimension shown, HashSet<string> seen, JArr parameters)
        {
            string name = "a dimension";
            try
            {
                IDimension d = (IDimension)shown.GetDimension2(0);
                name = Parameters.DimensionName(d.FullName);
                // A feature also shows the dimensions of the sketch it uses.
                if (!seen.Add(name)) return;
                if (d.DrivenState != (int)swDimensionDrivenState_e.swDimensionDriving)
                {
                    _ctx.Warn("dimension " + name + ": left out: it only measures the shape and does not drive it");
                    return;
                }
                string quantity = Quantity((swDimensionParamType_e)d.GetType());
                if (quantity == null) { _ctx.Warn("dimension " + name + ": left out: SolidWorks does not say what it measures"); return; }
                double value = First<double>(d.GetSystemValue3((int)swInConfigurationOpts_e.swThisConfiguration, null), "GetSystemValue3");
                parameters.Add(Parameters.Dimension(d.FullName, quantity, value));
            }
            catch (Exception ex)
            {
                if (BusyFilter.IsGone(ex)) throw;
                _ctx.Warn("dimension " + name + ": left out: it could not be read: " + ex.Message);
            }
        }

        private static string Quantity(swDimensionParamType_e type)
        {
            switch (type)
            {
                case swDimensionParamType_e.swDimensionParamTypeDoubleLinear: return "length";
                case swDimensionParamType_e.swDimensionParamTypeDoubleAngular: return "angle";
                case swDimensionParamType_e.swDimensionParamTypeInteger: return "unitless";
                default: return null;
            }
        }

        // ---- units ----

        /// <summary>What the document shows lengths and angles in, by SolidWorks' own names, such as swMM and swDEGREES.</summary>
        public JObj DocumentUnits()
        {
            try
            {
                int none = (int)swUserPreferenceOption_e.swDetailingNoOptionSpecified;
                int length = _doc.Extension.GetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitsLinear, none);
                int angle = _doc.Extension.GetUserPreferenceInteger((int)swUserPreferenceIntegerValue_e.swUnitsAngular, none);
                return new JObj().Add("length", ((swLengthUnit_e)length).ToString()).Add("angle", ((swAngleUnit_e)angle).ToString());
            }
            catch (Exception ex)
            {
                _ctx.Warn("the document's units could not be read: " + ex.Message);
                return null;
            }
        }
    }
}
