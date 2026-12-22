using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>
    /// The shape of a Hole Wizard hole, read from the feature's own profile sketch. That sketch is half of the hole's
    /// section: its y axis is the middle of the hole and points into the part, and y = 0 is the face the hole starts on.
    /// So the sizes are those of the hole that was really cut, whatever standard and type were picked.
    /// </summary>
    public sealed class HoleProfile
    {
        private const double Same = 1e-9;

        /// <summary>simple, counterbore, or countersink.</summary>
        public string Type;
        /// <summary>All in meters. Depth is that of the full diameter, without a drill point.</summary>
        public double Diameter, Depth, HeadDiameter, HeadDepth;
        /// <summary>In radians. The drill point's is pi for a flat bottom.</summary>
        public double SinkAngle, TipAngle = Math.PI;

        public static HoleProfile From(SketchData sketch)
        {
            List<double[]> p = Outline(sketch);
            // Each step goes straight down a wall, straight in along a floor, or slanted down and in.
            HoleProfile hole = new HoleProfile { Type = "simple" };
            int i = 1;
            if (p.Count > 4 && Down(p[1], p[2]) && In(p[2], p[3]))
            {
                hole.Type = "counterbore";
                hole.HeadDiameter = 2 * p[1][0];
                hole.HeadDepth = p[2][1];
                i = 3;
            }
            else if (p.Count > 4 && Slanted(p[1], p[2]))
            {
                hole.Type = "countersink";
                hole.HeadDiameter = 2 * p[1][0];
                hole.SinkAngle = 2 * Math.Atan2(p[1][0] - p[2][0], p[2][1] - p[1][1]);
                i = 2;
            }
            // What is left is the wall, and then a flat floor or a drill point.
            if (i + 3 != p.Count || !Down(p[i], p[i + 1])) throw Unknown();
            hole.Diameter = 2 * p[i][0];
            hole.Depth = p[i + 1][1];
            if (Slanted(p[i + 1], p[i + 2])) hole.TipAngle = 2 * Math.Atan2(p[i + 1][0], p[i + 2][1] - p[i + 1][1]);
            else if (!In(p[i + 1], p[i + 2])) throw Unknown();
            return hole;
        }

        private static Exception Unknown() { return new InvalidOperationException("its section is not a plain, counterbored, or countersunk hole, which is not translated"); }
        private static bool Down(double[] a, double[] b) { return Math.Abs(a[0] - b[0]) <= Same && b[1] - a[1] > Same; }
        private static bool In(double[] a, double[] b) { return Math.Abs(a[1] - b[1]) <= Same && a[0] - b[0] > Same; }
        private static bool Slanted(double[] a, double[] b) { return a[0] - b[0] > Same && b[1] - a[1] > Same; }

        /// <summary>The corners from the middle of the hole's mouth, outward, down, and back to the middle.</summary>
        private static List<double[]> Outline(SketchData sketch)
        {
            List<SketchCurve> left = new List<SketchCurve>();
            foreach (SketchCurve c in sketch.Curves)
            {
                if (c.Construction) continue;
                if (c.Kind != "swSketchLINE") throw Unknown();
                // The line along the middle only closes the section.
                if (Math.Abs(c.Start[0]) > Same || Math.Abs(c.End[0]) > Same) left.Add(c);
            }
            List<double[]> corners = new List<double[]> { new double[] { 0, 0 } };
            while (left.Count > 0)
            {
                double[] at = corners[corners.Count - 1];
                List<SketchCurve> next = left.FindAll(delegate(SketchCurve c) { return Near(c.Start, at) || Near(c.End, at); });
                if (next.Count != 1) throw Unknown();
                corners.Add(Near(next[0].Start, at) ? next[0].End : next[0].Start);
                left.Remove(next[0]);
            }
            if (corners.Count < 4 || !In(corners[1], corners[0]) || Math.Abs(corners[corners.Count - 1][0]) > Same) throw Unknown();
            return corners;
        }

        private static bool Near(double[] a, double[] b) { return Math.Abs(a[0] - b[0]) <= Same && Math.Abs(a[1] - b[1]) <= Same; }
    }
}
