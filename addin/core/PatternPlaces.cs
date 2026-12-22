using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>
    /// Finds the rule of a pattern in the places where SolidWorks really put the copies. Every single place has to follow
    /// from the rule, or the pattern is refused. So no option of the pattern can be misread without anyone noticing.
    /// </summary>
    public static class PatternPlaces
    {
        private const double Same = 1e-9;

        /// <summary>The step, in meters, of each direction. Second is null when there is one direction only.</summary>
        public static void Linear(PatternData p, out double[] first, out double[] second)
        {
            CheckCount(p);
            // The copies of the second direction follow one another.
            first = p.First > 1 ? Shift(p.Transforms[p.Second]) : null;
            second = p.Second > 1 ? Shift(p.Transforms[1]) : null;
            for (int n = 0; n < p.Transforms.Count; n++)
            {
                double[] expected = new double[3];
                for (int k = 0; k < 3; k++)
                    expected[k] = (first == null ? 0 : n / p.Second * first[k]) + (second == null ? 0 : n % p.Second * second[k]);
                if (!Geo.Close(Turn(p.Transforms[n]), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, Same) || !Geo.Close(Shift(p.Transforms[n]), expected, Same)) throw Uneven();
            }
        }

        /// <summary>The angle, in radians, from one copy to the next, counter-clockwise around the axis.</summary>
        public static double Circular(PatternData p, double[] axis)
        {
            CheckCount(p);
            // Any direction across the axis shows how far a copy is turned.
            double[] across = Unit(Geo.Cross(axis, Math.Abs(axis[0]) < 0.5 ? new double[] { 1, 0, 0 } : new double[] { 0, 1, 0 }));
            double[] beside = Geo.Cross(axis, across);
            double[] turned = Rotate(p.Transforms[1], across);
            double step = Math.Atan2(Geo.Dot(turned, beside), Geo.Dot(turned, across));
            for (int n = 0; n < p.Transforms.Count; n++)
            {
                double c = Math.Cos(n * step), s = Math.Sin(n * step);
                double[] t = p.Transforms[n], expected = new double[3], atAxis = Rotate(t, p.AxisStart), shift = Shift(t);
                for (int k = 0; k < 3; k++) { expected[k] = c * across[k] + s * beside[k]; atAxis[k] += shift[k]; }
                if (!Geo.Close(Rotate(t, across), expected, Same) || !Geo.Close(Rotate(t, axis), axis, Same) || !Geo.Close(atAxis, p.AxisStart, Same)) throw Uneven();
            }
            return step;
        }

        private static void CheckCount(PatternData p)
        {
            if (p.First < 1 || p.Second < 1 || p.First * p.Second < 2) throw new InvalidOperationException("it makes no copies");
            if (p.Transforms.Count != p.First * p.Second) throw new InvalidOperationException("the places of its copies could not all be read");
            foreach (double[] t in p.Transforms)
                if (t.Length < 13 || Math.Abs(t[12] - 1) > Same) throw new InvalidOperationException("the places of its copies could not all be read");
        }

        private static Exception Uneven() { return new InvalidOperationException("its copies are not evenly placed, which is not translated"); }

        // As everywhere in SolidWorks, a point is multiplied as a row and then moved.
        private static double[] Turn(double[] t) { double[] r = new double[9]; Array.Copy(t, r, 9); return r; }
        private static double[] Shift(double[] t) { return new double[] { t[9], t[10], t[11] }; }
        private static double[] Rotate(double[] t, double[] v)
        {
            double[] r = new double[3];
            for (int k = 0; k < 3; k++) r[k] = v[0] * t[k] + v[1] * t[3 + k] + v[2] * t[6 + k];
            return r;
        }

        public static double Length(double[] v) { return Math.Sqrt(Geo.Dot(v, v)); }

        public static double[] Unit(double[] v)
        {
            double length = Length(v);
            if (!(length > Same)) throw new InvalidOperationException("one of its directions has no length");
            return new double[] { Units.Clean(v[0] / length), Units.Clean(v[1] / length), Units.Clean(v[2] / length) };
        }
    }
}
