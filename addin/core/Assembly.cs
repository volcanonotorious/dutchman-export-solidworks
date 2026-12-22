using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>One component of an assembly, as plain values.</summary>
    public sealed class ComponentData
    {
        /// <summary>SolidWorks' name of this copy, such as Bolt-2.</summary>
        public string Name;
        public bool Suppressed;
        public bool Hidden;
        /// <summary>It is fixed in place, not held by mates.</summary>
        public bool Fixed;
        /// <summary>The 16 numbers of a MathTransform that puts it into the assembly that holds it.</summary>
        public double[] Transform;
    }

    /// <summary>Collects the parts of an assembly, each only once, and where their copies go.</summary>
    public sealed class AssemblyBuilder
    {
        private readonly JObj _documents = new JObj();
        // From a part's file and configuration to its name in the model.
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly JArr _refusals = new JArr();

        /// <summary>Something that is left out, with its reason.</summary>
        public void Refuse(string what, string why) { _refusals.Add(what + ": " + why); }

        /// <summary>The model's name for a part. The part is read when it comes up for the first time.</summary>
        /// <param name="file">Tells parts apart. It does not get into the model.</param>
        public string Document(string file, string title, string configuration, Func<JObj> read)
        {
            string key = file + "|" + configuration, name;
            if (_names.TryGetValue(key, out name)) return name;
            JObj part = read();
            name = title;
            for (int i = 2; _documents.Has(name); i++) name = title + " (" + i + ")";
            _names.Add(key, name);
            _documents.Add(name, part);
            return name;
        }

        /// <summary>A placed part, which has a document, or a placed subassembly, which has children.</summary>
        public static JObj Placed(ComponentData c, string document, JArr children)
        {
            JObj placed = new JObj().Add("name", c.Name).Add("suppressed", false).Add("visible", !c.Hidden).Add("grounded", c.Fixed).Add("matrix_mm", Matrix(c.Transform));
            return document != null ? placed.Add("document", document) : placed.Add("children", children);
        }

        public static JObj Suppressed(string name) { return new JObj().Add("name", name).Add("suppressed", true); }

        /// <summary>
        /// The model's placement: three rows of a rotation and a move in mm, for points written as columns. SolidWorks
        /// multiplies a point as a row, so its rotation is turned over.
        /// </summary>
        public static JArr Matrix(double[] t)
        {
            if (t == null || t.Length < 13) throw new InvalidOperationException("its place is incomplete");
            foreach (double v in t) if (double.IsNaN(v) || double.IsInfinity(v)) throw new InvalidOperationException("its place is not finite");
            double[] x = { t[0], t[1], t[2] }, y = { t[3], t[4], t[5] }, z = { t[6], t[7], t[8] };
            if (Math.Abs(t[12] - 1) > 1e-9 || Math.Abs(Geo.Dot(x, x) - 1) > 1e-9 || Math.Abs(Geo.Dot(y, y) - 1) > 1e-9 || !Geo.Close(Geo.Cross(x, y), z, 1e-9))
                throw new InvalidOperationException("its place is not a plain rotation and move");
            JArr m = new JArr();
            for (int row = 0; row < 3; row++)
            {
                m.Add(Units.Clean(t[row]));
                m.Add(Units.Clean(t[3 + row]));
                m.Add(Units.Clean(t[6 + row]));
                m.Add(Units.MToMm(t[9 + row]));
            }
            return m;
        }

        /// <summary>
        /// Names what an assembly holds besides its components. Their places are exact without the mates, but the parts
        /// can then be moved freely.
        /// </summary>
        public void LeaveOut(IEnumerable<TreeItem> tree, string where)
        {
            bool origin = false;
            foreach (TreeItem item in tree)
            {
                if (item.Type == "OriginProfileFeature") origin = true;
                if (item.Problem != null) Refuse(where + item.Name, "could not be read: " + item.Problem);
                else if (item.Type == "MateGroup")
                    foreach (TreeItem mate in item.Children) Refuse(where + mate.Name + " (" + mate.Type + ")", "mates are not translated; the components are exported at their places");
                else if (item.Type == "Reference" || Timeline.IsNotFeature(item) || item.Type == "RefPlane" && !origin) continue;
                else Refuse(where + item.Name + " (" + item.Type + ")", "features of an assembly are not translated; the components are exported at their places");
            }
        }

        public JObj Build(JArr occurrences)
        {
            return new JObj().Add("documents", _documents).Add("occurrences", occurrences).Add("refusals", _refusals);
        }
    }
}
