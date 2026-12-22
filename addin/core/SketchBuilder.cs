using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>Collects one sketch's curves, in meters and in the sketch's own coordinates, and finds the regions they enclose.</summary>
    public sealed class SketchBuilder
    {
        /// <summary>Two ends this close are the same point (1e-6 mm).</summary>
        private const double SamePoint = 1e-9;

        private sealed class Curve
        {
            public string Id;
            public bool Construction;
            /// <summary>Points along the curve, ends included. A circle's first and last points are the same.</summary>
            public List<double[]> Points;
            /// <summary>How far the curve can be from the straight pieces between its points.</summary>
            public double Error;
            /// <summary>Null for a line.</summary>
            public double[] Center;
        }

        private sealed class Ring
        {
            public JArr Ids = new JArr();
            public List<Curve> Curves = new List<Curve>();
            public int Depth;
            public Ring Parent;
        }

        private readonly string _id;
        private readonly string _name;
        private readonly SketchFrame _frame;
        private readonly JArr _lines = new JArr();
        private readonly JArr _arcs = new JArr();
        private readonly JArr _circles = new JArr();
        private readonly List<double[]> _pointCandidates = new List<double[]>();
        private readonly List<double[]> _used = new List<double[]>();
        private readonly List<Curve> _curves = new List<Curve>();

        public SketchBuilder(string id, string name, SketchFrame frame)
        {
            _id = id;
            _name = name;
            _frame = frame;
        }

        /// <summary>The sketch's id in the model.</summary>
        public string Id { get { return _id; } }
        public SketchFrame Frame { get { return _frame; } }

        private static JArr Mm(double x, double y) { return new JArr(Units.MToMm(x), Units.MToMm(y)); }

        public string AddLine(double x1, double y1, double x2, double y2, bool construction)
        {
            string id = "l" + (_lines.Count + 1);
            _lines.Add(new JObj().Add("id", id).Add("start", Mm(x1, y1)).Add("end", Mm(x2, y2)).Add("construction", construction));
            Keep(id, construction, 0, new[] { x1, y1 }, new[] { x2, y2 });
            return id;
        }

        /// <summary>An arc that runs counter-clockwise from start to end, or clockwise when told so.</summary>
        public string AddArc(double cx, double cy, double sx, double sy, double ex, double ey, bool clockwise, bool construction)
        {
            if (clockwise) { double x = sx, y = sy; sx = ex; sy = ey; ex = x; ey = y; }
            double radius = Distance(new[] { cx, cy }, new[] { sx, sy });
            if (Math.Abs(radius - Distance(new[] { cx, cy }, new[] { ex, ey })) > SamePoint)
                throw new InvalidOperationException("an arc's ends are not equally far from its center");
            double sweep = Geo.CcwSweepRad(cx, cy, sx, sy, ex, ey);
            string id = "a" + (_arcs.Count + 1);
            _arcs.Add(new JObj().Add("id", id).Add("center", Mm(cx, cy)).Add("start", Mm(sx, sy)).Add("end", Mm(ex, ey))
                .Add("radius_mm", Units.MToMm(radius)).Add("sweep_deg", Units.RadToDeg(sweep)).Add("construction", construction));
            _used.Add(new[] { cx, cy });
            KeepRound(id, construction, cx, cy, radius, Math.Atan2(sy - cy, sx - cx), sweep, new[] { sx, sy }, new[] { ex, ey });
            return id;
        }

        public string AddCircle(double cx, double cy, double radius, bool construction)
        {
            string id = "c" + (_circles.Count + 1);
            _circles.Add(new JObj().Add("id", id).Add("center", Mm(cx, cy)).Add("radius_mm", Units.MToMm(radius)).Add("construction", construction));
            _used.Add(new[] { cx, cy });
            double[] seam = { cx + radius, cy };
            KeepRound(id, construction, cx, cy, radius, 0, 2 * Math.PI, seam, seam);
            return id;
        }

        /// <summary>A sketch point. Only a point that no curve uses is written.</summary>
        public void AddPoint(double x, double y) { _pointCandidates.Add(new[] { x, y }); }

        private void KeepRound(string id, bool construction, double cx, double cy, double r, double from, double sweep, double[] start, double[] end)
        {
            int n = Math.Max(2, (int)Math.Ceiling(sweep / 0.01));
            double[][] points = new double[n + 1][];
            for (int i = 0; i <= n; i++) points[i] = new[] { cx + r * Math.Cos(from + sweep * i / n), cy + r * Math.Sin(from + sweep * i / n) };
            points[0] = start;
            points[n] = end;
            Keep(id, construction, r * (1 - Math.Cos(sweep / n / 2)), points);
            _curves[_curves.Count - 1].Center = new[] { cx, cy };
        }

        private void Keep(string id, bool construction, double error, params double[][] points)
        {
            _curves.Add(new Curve { Id = id, Construction = construction, Error = error, Points = new List<double[]>(points) });
            _used.Add(points[0]);
            _used.Add(points[points.Length - 1]);
        }

        public JObj Build()
        {
            JArr points = new JArr();
            foreach (double[] p in _pointCandidates)
            {
                if (_used.Exists(delegate(double[] u) { return Distance(u, p) <= SamePoint; })) continue;
                points.Add(new JObj().Add("id", "p" + (points.Count + 1)).Add("position", Mm(p[0], p[1])));
            }
            return new JObj().Add("id", _id).Add("name", _name).Add("kind", "sketch").Add("suppressed", false).Add("plane", _frame.Plane())
                .Add("lines", _lines).Add("arcs", _arcs).Add("circles", _circles).Add("points", points)
                .Add("constraints", new JArr()).Add("dimensions", new JArr());
        }

        /// <summary>
        /// A line through two points of the part, in meters, as the model names an axis: a line of this sketch, or the
        /// sketch's own x or y axis.
        /// </summary>
        public JObj Axis(double[] start, double[] end)
        {
            double[] a = _frame.ToSketch(start), b = _frame.ToSketch(end);
            if (Math.Abs(a[2]) > SamePoint || Math.Abs(b[2]) > SamePoint) throw new InvalidOperationException("its axis is not in the plane of its sketch");
            if (Distance(a, b) <= SamePoint) throw new InvalidOperationException("its axis has no direction");
            foreach (Curve c in _curves)
                if (c.Id[0] == 'l' && OnLine(c.Points[0], a, b) && OnLine(c.Points[1], a, b))
                    return new JObj().Add("type", "sketch_line").Add("entity", c.Id);
            foreach (string axis in new[] { "x", "y" })
                if (OnLine(new double[] { 0, 0 }, a, b) && OnLine(axis == "x" ? new double[] { 1, 0 } : new double[] { 0, 1 }, a, b))
                    return new JObj().Add("type", "sketch_axis").Add("axis", axis);
            throw new InvalidOperationException("its axis is not a line of its sketch and not one of the sketch's own axes");
        }

        /// <summary>Whether a point is on the endless line through a and b.</summary>
        private static bool OnLine(double[] p, double[] a, double[] b)
        {
            double cross = (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);
            return Math.Abs(cross) / Distance(a, b) <= SamePoint * Math.Max(1, Distance(p, a) / Distance(a, b));
        }

        /// <summary>
        /// The sketch's curves as one path that starts on the plane of a profile and leaves it at a right angle, in the
        /// order in which the path runs.
        /// </summary>
        public JArr Path(SketchFrame profile)
        {
            List<Curve> left = _curves.FindAll(delegate(Curve c) { return !c.Construction; });
            if (left.Count == 0) throw new InvalidOperationException("its path has no curves");
            double[] at = null;
            foreach (Curve c in left)
                foreach (double[] end in new[] { c.Points[0], c.Points[c.Points.Count - 1] })
                {
                    double[] p = end;
                    if (left.FindAll(delegate(Curve o) { return Ends(o, p); }).Count != 1 || Distance(c.Points[0], c.Points[c.Points.Count - 1]) <= SamePoint) continue;
                    if (Math.Abs(profile.ToSketch(_frame.ToPart(p))[2]) > SamePoint) continue;
                    if (at != null) throw new InvalidOperationException("both ends of its path are on the plane of its profile, so where it starts is not certain");
                    at = p;
                }
            if (at == null) throw new InvalidOperationException("its path does not start on the plane of its profile, which is not translated");

            JArr ids = new JArr();
            double[] way = null;
            while (left.Count > 0)
            {
                double[] here = at;
                List<Curve> next = left.FindAll(delegate(Curve c) { return Ends(c, here); });
                if (next.Count != 1) throw new InvalidOperationException("its path is not one unbroken line");
                bool forward = Distance(next[0].Points[0], here) <= SamePoint;
                double[] leaves = Way(next[0], forward, false);
                if (way == null)
                {
                    double[] a = _frame.ToPart(here), b = _frame.ToPart(new[] { here[0] + leaves[0], here[1] + leaves[1] });
                    if (Math.Abs(Math.Abs(profile.ToSketch(b)[2] - profile.ToSketch(a)[2]) - 1) > 1e-9) throw new InvalidOperationException("its path does not leave its profile at a right angle, which is not translated yet");
                }
                else if (Distance(way, leaves) > 1e-6) throw new InvalidOperationException("its path has a sharp corner, which is not translated yet");
                ids.Add(next[0].Id);
                way = Way(next[0], forward, true);
                at = next[0].Points[forward ? next[0].Points.Count - 1 : 0];
                left.Remove(next[0]);
            }
            return ids;
        }

        private static bool Ends(Curve c, double[] at) { return Distance(c.Points[0], at) <= SamePoint || Distance(c.Points[c.Points.Count - 1], at) <= SamePoint; }

        /// <summary>The direction, one long, in which a curve is run through at its start or its end. Arcs are kept counter-clockwise.</summary>
        private static double[] Way(Curve c, bool forward, bool atEnd)
        {
            double[] first = c.Points[0], last = c.Points[c.Points.Count - 1], d;
            if (c.Center == null) d = new[] { last[0] - first[0], last[1] - first[1] };
            else
            {
                double[] p = forward == atEnd ? last : first;
                d = new[] { c.Center[1] - p[1], p[0] - c.Center[0] };
            }
            double length = Math.Sqrt(d[0] * d[0] + d[1] * d[1]) * (forward ? 1 : -1);
            return new[] { d[0] / length, d[1] / length };
        }

        // ---- regions ----

        /// <summary>
        /// What SolidWorks fills when no contour is selected: every closed loop, less the loops directly inside it, and
        /// again for a loop inside a hole. SolidWorks makes such a feature only from loops that do not cross. Anything
        /// that is not plainly that, such as an open end or a branch, is refused.
        /// </summary>
        public JArr DefaultProfiles()
        {
            List<Ring> rings = Rings();
            for (int i = 0; i < rings.Count; i++)
                for (int k = i + 1; k < rings.Count; k++) RequireApart(rings[i], rings[k]);
            foreach (Ring ring in rings)
                foreach (Ring other in rings)
                    if (ring != other && Inside(other, ring.Curves[0].Points[0])) ring.Depth++;
            foreach (Ring ring in rings)
                foreach (Ring other in rings)
                    if (other.Depth == ring.Depth - 1 && Inside(other, ring.Curves[0].Points[0])) ring.Parent = other;
            JArr profiles = new JArr();
            foreach (Ring ring in rings)
            {
                if (ring.Depth % 2 != 0) continue;
                JArr loops = new JArr(new JObj().Add("outer", true).Add("curves", ring.Ids));
                foreach (Ring hole in rings) if (hole.Parent == ring) loops.Add(new JObj().Add("outer", false).Add("curves", hole.Ids));
                profiles.Add(new JObj().Add("loops", loops));
            }
            return profiles;
        }

        private List<Ring> Rings()
        {
            List<Curve> left = _curves.FindAll(delegate(Curve c) { return !c.Construction; });
            if (left.Count == 0) throw new InvalidOperationException("the sketch has no closed contour");
            List<Ring> rings = new List<Ring>();
            while (left.Count > 0)
            {
                Ring ring = new Ring();
                Curve curve = left[0];
                double[] start = curve.Points[0], end = curve.Points[curve.Points.Count - 1];
                while (true)
                {
                    left.Remove(curve);
                    ring.Curves.Add(curve);
                    ring.Ids.Add(curve.Id);
                    if (Distance(end, start) <= SamePoint) break;
                    double[] at = end;
                    List<Curve> next = left.FindAll(delegate(Curve c) { return Distance(c.Points[0], at) <= SamePoint || Distance(c.Points[c.Points.Count - 1], at) <= SamePoint; });
                    if (next.Count != 1) throw new InvalidOperationException(next.Count == 0 ? "a contour is open" : "a contour branches");
                    curve = next[0];
                    end = Distance(curve.Points[0], at) <= SamePoint ? curve.Points[curve.Points.Count - 1] : curve.Points[0];
                }
                double[] corner = start;
                if (left.Exists(delegate(Curve c) { return Distance(c.Points[0], corner) <= SamePoint || Distance(c.Points[c.Points.Count - 1], corner) <= SamePoint; }))
                    throw new InvalidOperationException("a contour branches");
                rings.Add(ring);
            }
            return rings;
        }

        /// <summary>Refuse two rings that cross, touch, or are closer than the straight pieces can tell.</summary>
        private static void RequireApart(Ring first, Ring second)
        {
            foreach (Curve c in first.Curves)
                foreach (Curve d in second.Curves)
                {
                    double near = c.Error + d.Error + SamePoint;
                    if (BoxesApart(c.Points, d.Points, near)) continue;
                    for (int i = 1; i < c.Points.Count; i++)
                        for (int k = 1; k < d.Points.Count; k++)
                        {
                            double[] a = c.Points[i - 1], b = c.Points[i], e = d.Points[k - 1], f = d.Points[k];
                            if (Side(a, b, e) != Side(a, b, f) && Side(e, f, a) != Side(e, f, b)
                                || SegmentDistance(a, e, f) <= near || SegmentDistance(b, e, f) <= near
                                || SegmentDistance(e, a, b) <= near || SegmentDistance(f, a, b) <= near)
                                throw new InvalidOperationException("two contours cross, touch, or are too close to tell apart");
                        }
                }
        }

        private static bool BoxesApart(List<double[]> a, List<double[]> b, double near)
        {
            for (int axis = 0; axis < 2; axis++)
            {
                double aLow = double.MaxValue, aHigh = double.MinValue, bLow = double.MaxValue, bHigh = double.MinValue;
                foreach (double[] p in a) { aLow = Math.Min(aLow, p[axis]); aHigh = Math.Max(aHigh, p[axis]); }
                foreach (double[] p in b) { bLow = Math.Min(bLow, p[axis]); bHigh = Math.Max(bHigh, p[axis]); }
                if (aLow > bHigh + near || bLow > aHigh + near) return true;
            }
            return false;
        }

        private static bool Side(double[] a, double[] b, double[] p)
        {
            return (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]) > 0;
        }

        /// <summary>Whether the point, which is known to be clear of the ring's edge, is inside it.</summary>
        private static bool Inside(Ring ring, double[] p)
        {
            bool inside = false;
            foreach (Curve c in ring.Curves)
                for (int i = 1; i < c.Points.Count; i++)
                {
                    double[] a = c.Points[i - 1], b = c.Points[i];
                    if (a[1] > p[1] != b[1] > p[1] && p[0] < a[0] + (p[1] - a[1]) * (b[0] - a[0]) / (b[1] - a[1])) inside = !inside;
                }
            return inside;
        }

        private static double Distance(double[] a, double[] b)
        {
            double dx = a[0] - b[0], dy = a[1] - b[1];
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double SegmentDistance(double[] p, double[] a, double[] b)
        {
            double dx = b[0] - a[0], dy = b[1] - a[1], length2 = dx * dx + dy * dy;
            double t = length2 == 0 ? 0 : Math.Max(0, Math.Min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / length2));
            return Distance(p, new[] { a[0] + t * dx, a[1] + t * dy });
        }
    }
}
