using System;

namespace Dutchman.Export
{
    /// <summary>Where a sketch lies in the part.</summary>
    public sealed class SketchFrame
    {
        public readonly double[] OriginMm;
        public readonly double[] X;
        public readonly double[] Y;

        private SketchFrame(double[] originMm, double[] x, double[] y)
        {
            OriginMm = originMm;
            X = x;
            Y = y;
        }

        /// <summary>
        /// From the numbers of ISketch.ModelToSketchTransform: nine for the rotation, three for the move in meters, and one
        /// for the scale. SolidWorks multiplies a point, as a row, by the rotation and then adds the move. That goes from
        /// the part to the sketch, so this is its inverse.
        /// </summary>
        public static SketchFrame FromModelToSketch(double[] t)
        {
            if (t == null || t.Length < 13) throw new InvalidOperationException("the sketch's transform is incomplete");
            foreach (double v in t) if (double.IsNaN(v) || double.IsInfinity(v)) throw new InvalidOperationException("the sketch's transform is not finite");
            if (Math.Abs(t[12] - 1) > 1e-9) throw new InvalidOperationException("the sketch's transform has a scale of " + Json.Number(t[12]));
            // The inverse of a rotation is its transpose, so the sketch's axes are the columns.
            double[] x = { t[0], t[3], t[6] }, y = { t[1], t[4], t[7] }, z = { t[2], t[5], t[8] };
            if (Math.Abs(Geo.Dot(x, x) - 1) > 1e-9 || Math.Abs(Geo.Dot(y, y) - 1) > 1e-9 || !Geo.Close(Geo.Cross(x, y), z, 1e-9))
                throw new InvalidOperationException("the sketch's transform is not a plain rotation and move");
            double[] origin = new double[3];
            for (int i = 0; i < 3; i++) origin[i] = Units.MToMm(-(t[9] * x[i] + t[10] * y[i] + t[11] * z[i]));
            return new SketchFrame(origin, x, y);
        }

        /// <summary>A point of the part, in meters, in the sketch's own coordinates: along x, along y, and out of the sketch.</summary>
        public double[] ToSketch(double[] p)
        {
            double[] d = { p[0] - OriginMm[0] / 1000, p[1] - OriginMm[1] / 1000, p[2] - OriginMm[2] / 1000 };
            return new[] { Geo.Dot(d, X), Geo.Dot(d, Y), Geo.Dot(d, Geo.Cross(X, Y)) };
        }

        /// <summary>The place in the part, in meters, of a point of the sketch.</summary>
        public double[] ToPart(double[] p)
        {
            double[] at = new double[3];
            for (int i = 0; i < 3; i++) at[i] = OriginMm[i] / 1000 + p[0] * X[i] + p[1] * Y[i];
            return at;
        }

        public JObj Plane()
        {
            JObj plane = new JObj().Add("origin", Vector(OriginMm)).Add("x_dir", Vector(X)).Add("y_dir", Vector(Y));
            double offset;
            string standard = Geo.StandardPlane(OriginMm, X, Y, out offset);
            if (standard != null) plane.Add("standard", standard).Add("offset_mm", offset);
            return plane;
        }

        private static JArr Vector(double[] v) { return new JArr(Units.Clean(v[0]), Units.Clean(v[1]), Units.Clean(v[2])); }
    }
}
