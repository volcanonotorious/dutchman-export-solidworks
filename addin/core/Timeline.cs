using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>What SolidWorks says about one item of the feature tree, as plain values.</summary>
    public sealed class TreeItem
    {
        /// <summary>SolidWorks' own number for the feature, unique in the part. Null when it could not be read.</summary>
        public int? Id;
        public string Name;
        public string Type;
        public bool Suppressed;
        /// <summary>The feature comes after the rollback bar.</summary>
        public bool RolledBack;
        /// <summary>Why the item could not be read, or null.</summary>
        public string Problem;
        /// <summary>What defines the feature, such as a SketchData, or null when this version does not read its type.</summary>
        public object Data;
        public readonly List<TreeItem> Children = new List<TreeItem>();
    }

    /// <summary>Turns the feature tree into the model's timeline.</summary>
    public static class Timeline
    {
        public const string NotReadYet = "this version does not read this type of feature yet";
        private const string Origin = "OriginProfileFeature";
        private const string Plane = "RefPlane";

        // Items the tree shows that are not modeling steps. A type that is not here is listed as a feature, so an
        // unknown type is reported and never dropped.
        private static readonly HashSet<string> NotFeatures = new HashSet<string>
        {
            "CommentsFolder", "FavoriteFolder", "HistoryFolder", "SelectionSetFolder", "SensorFolder", "DocsFolder",
            "DetailCabinet", "NotesAreaFtrFolder", "InkMarkupFolder", "EqnFolder", "MaterialFolder", "SolidBodyFolder",
            "SurfaceBodyFolder",
            "EnvFolder", "AmbientLight", "DirectionLight", "CutListFolder", "SubWeldFolder", "FtrFolder", Origin
        };

        /// <summary>An item of the tree that is not a modeling step, such as a folder.</summary>
        public static bool IsNotFeature(TreeItem item) { return NotFeatures.Contains(item.Type ?? ""); }

        public static bool IsSketch(TreeItem item)
        {
            return item.Type == "ProfileFeature" || item.Type == "3DProfileFeature";
        }

        /// <summary>The feature's type. A feature made with Instant3D says "ICE" to GetTypeName2; the older GetTypeName gives its real type.</summary>
        public static string TypeName(string typeName2, Func<string> typeName)
        {
            if (typeName2 != "ICE") return typeName2;
            string real = typeName();
            return string.IsNullOrEmpty(real) ? typeName2 : real;
        }

        /// <summary>
        /// The features in tree order. A sketch that a feature uses is that feature's child in SolidWorks; it goes just
        /// before the first feature that uses it, and only once.
        /// </summary>
        public static JArr Build(IList<TreeItem> tree, string configuration, ExportContext ctx)
        {
            JArr timeline = new JArr();
            HashSet<string> listed = new HashSet<string>();
            PartTranslator translator = new PartTranslator(ctx);
            // SolidWorks makes the three built-in planes before the origin.
            int origin = -1;
            for (int i = 0; i < tree.Count && origin < 0; i++) if (tree[i].Type == Origin) origin = i;
            for (int i = 0; i < tree.Count; i++)
                Walk(timeline, listed, translator, tree[i], i < origin, configuration, ctx);
            if (Any(tree, delegate(TreeItem item) { return item.RolledBack; }))
                ctx.Warn("the part is rolled back: the features after the rollback bar are listed but left out");
            return timeline;
        }

        private static bool Any(IList<TreeItem> items, Func<TreeItem, bool> test)
        {
            foreach (TreeItem item in items) if (test(item) || Any(item.Children, test)) return true;
            return false;
        }

        private static void Walk(JArr timeline, HashSet<string> listed, PartTranslator translator, TreeItem item, bool beforeOrigin, string configuration, ExportContext ctx)
        {
            if (item.Problem == null && (NotFeatures.Contains(item.Type) || beforeOrigin && item.Type == Plane))
            {
                ctx.NotFeatures.Add(item.Name + " (" + item.Type + ")");
                // What a folder holds is not lost with the folder.
                foreach (TreeItem child in item.Children) Walk(timeline, listed, translator, child, false, configuration, ctx);
                return;
            }
            foreach (TreeItem child in item.Children)
            {
                // The sketches of a flat pattern only show the unfolded sheet.
                if (child.Problem != null || IsSketch(child) && item.Type != "FlatPattern") Add(timeline, listed, translator, child, configuration, ctx);
                else ctx.Warn(item.Name + ": " + child.Name + " (" + child.Type + ") is part of this feature and is not listed on its own");
            }
            Add(timeline, listed, translator, item, configuration, ctx);
        }

        private static void Add(JArr timeline, HashSet<string> listed, PartTranslator translator, TreeItem item, string configuration, ExportContext ctx)
        {
            // Without a number two features cannot be told apart for certain, so both stay in the list.
            if (item.Id.HasValue && !listed.Add(item.Id.Value.ToString())) return;
            string why = NotReadYet, id = ctx.NextId();
            if (item.Problem != null) why = "could not be read: " + item.Problem;
            else if (item.RolledBack) why = "after the rollback bar, so not part of the current shape";
            else if (item.Suppressed) why = "suppressed in configuration " + configuration;
            else
            {
                try
                {
                    JObj feature = translator.Translate(item, id);
                    if (feature != null) { timeline.Add(feature); return; }
                }
                catch (InvalidOperationException ex) { why = ex.Message; }
            }
            if (!item.Suppressed && !item.RolledBack) translator.LeftOut(item);
            timeline.Add(ModelBuilder.Unsupported(id, item.Name ?? "?", item.Suppressed || item.RolledBack, item.Type ?? "unknown", why));
        }
    }
}
