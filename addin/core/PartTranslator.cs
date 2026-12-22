using System;
using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>
    /// Translates one feature after the other from plain values into the model. A feature that has no exact translation
    /// throws an InvalidOperationException whose message is the reason that goes into the model.
    /// </summary>
    public sealed class PartTranslator
    {
        private readonly Dictionary<int, SketchBuilder> _sketches = new Dictionary<int, SketchBuilder>();
        // Every feature that is in the model, by its SolidWorks id.
        private readonly Dictionary<int, JObj> _done = new Dictionary<int, JObj>();
        private readonly BodyNames _bodies = new BodyNames();
        private readonly ExportContext _ctx;
        // The base flange's sketch and thickness in meters, once there is one.
        private SketchFrame _sheet;
        private double _thickness;

        public PartTranslator(ExportContext ctx) { _ctx = ctx; }

        /// <summary>The feature in the model, or null when this version does not read its type.</summary>
        public JObj Translate(TreeItem item, string id)
        {
            JObj feature = Read(item, id);
            if (feature != null && item.Id.HasValue) _done[item.Id.Value] = feature;
            return feature;
        }

        private JObj Read(TreeItem item, string id)
        {
            if (item.Data is SketchData) return Sketch(item, (SketchData)item.Data, id);
            if (item.Data is ExtrudeData) return Extrude(item, (ExtrudeData)item.Data, id);
            if (item.Data is RevolveData) return Revolve(item, (RevolveData)item.Data, id);
            if (item.Data is EdgeFeatureData) return item.Type == "Chamfer" ? Chamfer(item, (EdgeFeatureData)item.Data, id) : Fillet(item, (EdgeFeatureData)item.Data, id);
            if (item.Data is HoleData) return Hole(item, (HoleData)item.Data, id);
            // Only the shape's own features are in the model. A feature that uses an axis carries the axis's place itself.
            if (item.Type == "RefAxis") throw new InvalidOperationException("the model has no reference axes. Features that use this one are not affected");
            if (item.Type == "SheetMetal") throw new InvalidOperationException("it only holds the settings of the sheet, which are exported with its base flange");
            if (item.Type == "Hem") throw new InvalidOperationException("hems are not translated yet: SolidWorks can keep a hem inside the outline of the sheet, and the model has no such setting");
            if (item.Type == "CornerRelief") throw new InvalidOperationException("how the corners of flanges meet is not translated yet");
            if (item.Data is BaseFlangeData) return BaseFlange(item, (BaseFlangeData)item.Data, id);
            if (item.Data is EdgeFlangeData) return EdgeFlange(item, (EdgeFlangeData)item.Data, id);
            if (item.Data is ShellData) return Shell(item, (ShellData)item.Data, id);
            if (item.Data is SectionFeatureData) return item.Type.StartsWith("Blend") ? Loft(item, (SectionFeatureData)item.Data, id) : Sweep(item, (SectionFeatureData)item.Data, id);
            if (item.Data is PatternData) return Pattern(item, (PatternData)item.Data, id);
            return null;
        }

        private static JObj Feature(string id, TreeItem item, string kind)
        {
            return new JObj().Add("id", id).Add("name", item.Name).Add("kind", kind).Add("suppressed", false);
        }

        /// <summary>A feature that is part of the shape was left out.</summary>
        public void LeftOut(TreeItem item)
        {
            if (!Timeline.IsSketch(item) && item.Type != "RefPlane" && item.Type != "RefAxis" && item.Type != "Helix" && item.Type != "SheetMetal") _bodies.Lose(item.Name + " is left out");
        }

        // ---- sketches ----

        private JObj Sketch(TreeItem item, SketchData data, string id)
        {
            if (data.Is3D) throw new InvalidOperationException("3D sketches are not translated");
            SketchBuilder sketch = new SketchBuilder(id, item.Name, SketchFrame.FromModelToSketch(data.ModelToSketch));
            foreach (SketchCurve c in data.Curves) Add(sketch, c);
            foreach (double[] p in data.Points) sketch.AddPoint(p[0], p[1]);
            JObj built = sketch.Build();
            if (item.Id.HasValue) _sketches[item.Id.Value] = sketch;
            return built;
        }

        private static void Add(SketchBuilder sketch, SketchCurve c)
        {
            switch (c.Kind)
            {
                case "swSketchLINE":
                    if (c.Infinite) throw new InvalidOperationException("it has an infinite line");
                    sketch.AddLine(c.Start[0], c.Start[1], c.End[0], c.End[1], c.Construction);
                    return;
                case "swSketchARC":
                    if (c.Circle) sketch.AddCircle(c.Center[0], c.Center[1], c.Radius, c.Construction);
                    else if (c.Turn != 1 && c.Turn != -1) throw new InvalidOperationException("an arc does not say which way it turns");
                    else sketch.AddArc(c.Center[0], c.Center[1], c.Start[0], c.Start[1], c.End[0], c.End[1], c.Turn < 0, c.Construction);
                    return;
                default: throw new InvalidOperationException("it has a curve of the kind " + c.Kind + ", which is not translated");
            }
        }

        /// <summary>The one flat sketch among a feature's children.</summary>
        private SketchBuilder SketchOf(TreeItem item)
        {
            TreeItem found = null;
            foreach (TreeItem child in item.Children)
            {
                if (!Timeline.IsSketch(child)) continue;
                if (found != null) throw new InvalidOperationException("it uses more than one sketch");
                found = child;
            }
            if (found == null) throw new InvalidOperationException("its sketch was not found");
            return SketchById(found.Id, "its sketch, " + found.Name + ",");
        }

        private SketchBuilder SketchById(int? id, string what)
        {
            SketchBuilder sketch;
            if (!id.HasValue || !_sketches.TryGetValue(id.Value, out sketch)) throw new InvalidOperationException(what + " is left out");
            return sketch;
        }

        // ---- extrudes ----

        private JObj Extrude(TreeItem item, ExtrudeData e, string id)
        {
            bool cut = item.Type == "Cut";
            CheckProfileFeature(e, cut, e.IsBase || e.IsBoss);
            if (e.Start != "swStartSketchPlane") throw new InvalidOperationException("it does not start on its sketch plane (" + e.Start + "), which is not translated");
            if (e.PickedDirection) throw new InvalidOperationException("it does not go straight out of its sketch, which is not translated");
            if (e.FlipSideToCut) throw new InvalidOperationException("it cuts away the outside of its sketch, which is not translated");
            SketchBuilder sketch = SketchOf(item);
            JArr profiles = sketch.DefaultProfiles();
            // Without "reverse", a boss goes along the sketch's normal and a cut goes against it.
            JObj extent = Extrusion.Extent(e.First, e.Second, cut == e.Reversed);
            if (!cut && (string)extent.Get("type") == "through_all") throw new InvalidOperationException("a boss that goes through all is not translated");
            JObj feature = Feature(id, item, "extrude").Add("sketch", sketch.Id).Add("profiles", profiles);
            bool separate = !cut && (e.IsBase || !e.Merge);
            feature.Add("operation", cut ? "cut" : separate ? "new" : "join").Add("extent", extent);
            Extrusion.AddTaper(feature, e.First, e.Second, cut == e.Reversed);
            AddBodies(feature, item, e, separate);
            return feature;
        }

        private static void CheckProfileFeature(ProfileFeatureData f, bool cut, bool adds)
        {
            if (cut == adds) throw new InvalidOperationException("SolidWorks does not say clearly whether it adds or cuts");
            if (f.Thin) throw new InvalidOperationException("it has a thin wall, which is not translated");
            if (f.PickedContours > 0) throw new InvalidOperationException("it uses picked contours of its sketch, which are not translated");
        }

        private void AddBodies(JObj feature, TreeItem item, ProfileFeatureData e, bool separate)
        {
            // The body names come last, so that a refused feature leaves them as they were.
            if (separate)
            {
                _bodies.Made(item.Name);
                feature.Add("body_name", item.Name);
            }
            else
            {
                JArr targets = _bodies.Targets(item.Name, e.Scoped, e.AutoScope, e.ScopeBodies);
                if (targets != null) feature.Add("targets", targets);
            }
        }

        // ---- revolves ----

        private JObj Revolve(TreeItem item, RevolveData r, string id)
        {
            bool cut = item.Type == "RevCut";
            CheckProfileFeature(r, cut, r.IsBoss);
            // Which way a part of a turn goes is not confirmed on a real part yet.
            if (Math.Abs(r.FirstAngle - 2 * Math.PI) > 1e-9 || r.SecondAngle != 0) throw new InvalidOperationException("it is not one full turn, which is not translated yet");
            SketchBuilder sketch = SketchOf(item);
            JArr profiles = sketch.DefaultProfiles();
            bool separate = !cut && !r.Merge;
            JObj feature = Feature(id, item, "revolve").Add("sketch", sketch.Id).Add("profiles", profiles).Add("axis", sketch.Axis(r.AxisStart, r.AxisEnd))
                .Add("angle_deg", 360).Add("operation", cut ? "cut" : separate ? "new" : "join");
            AddBodies(feature, item, r, separate);
            if (feature.Has("targets")) throw new InvalidOperationException("it changes one of several bodies, which the model cannot say for a revolve");
            return feature;
        }

        // ---- sweeps ----

        private JObj Sweep(TreeItem item, SectionFeatureData s, string id)
        {
            bool cut = item.Type == "SweepCut";
            if (s.Odd != null) throw new InvalidOperationException(s.Odd);
            CheckProfileFeature(s, cut, s.IsBoss);
            SketchBuilder profile = SketchById(s.Sections[0], "the sketch of its profile"), path = SketchById(s.Path, "the sketch of its path");
            JArr profiles = profile.DefaultProfiles();
            // The first sweep of a part says "merge" too, although there is nothing to merge with.
            bool separate = !cut && (!s.Merge || _bodies.None);
            JObj feature = Feature(id, item, "sweep").Add("sketch", profile.Id).Add("profiles", profiles).Add("path_sketch", path.Id).Add("path", path.Path(profile.Frame))
                .Add("orientation", "perpendicular").Add("operation", cut ? "cut" : separate ? "new" : "join");
            AddBodies(feature, item, s, separate);
            return feature;
        }

        // ---- lofts ----

        private JObj Loft(TreeItem item, SectionFeatureData l, string id)
        {
            bool cut = item.Type == "BlendCut";
            if (l.Odd != null) throw new InvalidOperationException(l.Odd);
            CheckProfileFeature(l, cut, l.IsBoss);
            // With two sections the sides are straight. With more, how they curve in between is up to each program.
            if (l.Sections.Count != 2) throw new InvalidOperationException("it has " + l.Sections.Count + " sections, and only lofts between two are translated yet");
            JArr sections = new JArr();
            foreach (int? section in l.Sections)
            {
                SketchBuilder sketch = SketchById(section, "the sketch of a section");
                JArr profiles = sketch.DefaultProfiles();
                if (profiles.Count != 1) throw new InvalidOperationException("a section has more than one region, which is not translated");
                sections.Add(new JObj().Add("sketch", sketch.Id).Add("profiles", profiles));
            }
            bool separate = !cut && (!l.Merge || _bodies.None);
            JObj feature = Feature(id, item, "loft").Add("sections", sections).Add("operation", cut ? "cut" : separate ? "new" : "join");
            AddBodies(feature, item, l, separate);
            return feature;
        }

        // ---- shells ----

        private JObj Shell(TreeItem item, ShellData s, string id)
        {
            // Only this direction was seen on a real part so far, where the outside stayed as it was.
            if (s.Direction != 0) throw new InvalidOperationException("its walls do not go inward, which is not translated yet");
            if (s.OtherThicknesses > 0) throw new InvalidOperationException("some of its walls have a thickness of their own, which is not translated");
            if (!(s.Thickness > 0)) throw new InvalidOperationException("its thickness is not a positive length");
            // Without an open face nothing tells which body it is.
            if (s.Faces.Count == 0) throw new InvalidOperationException("it has no open face, which is not translated yet");
            JArr faces = new JArr();
            foreach (double[] face in s.Faces) faces.Add(Point(face));
            if (_bodies.Changed(item.Name, s.Body) != null && _bodies.Several) throw new InvalidOperationException("it changes one of several bodies, which the model cannot say for a shell");
            return Feature(id, item, "shell").Add("thickness_mm", Units.MToMm(s.Thickness)).Add("direction", "inside").Add("faces", faces);
        }

        // ---- holes ----

        private JObj Hole(TreeItem item, HoleData h, string id)
        {
            if (h.Positions.Count == 0) throw new InvalidOperationException("it has no position");
            // Of its two sketches, one holds the positions and one the section. The section starts at one of the positions.
            SketchData section = null;
            SketchFrame frame = null;
            foreach (TreeItem child in item.Children)
            {
                SketchData data = child.Data as SketchData;
                if (data == null || data.Is3D || data.Curves.Count == 0) continue;
                if (section != null) throw new InvalidOperationException("it has more than one sketch that could be its section");
                section = data;
                frame = SketchFrame.FromModelToSketch(data.ModelToSketch);
            }
            if (section == null) throw new InvalidOperationException("its section was not found");
            double[] start = { frame.OriginMm[0] / 1000, frame.OriginMm[1] / 1000, frame.OriginMm[2] / 1000 };
            if (!h.Positions.Exists(delegate(double[] p) { return Geo.Close(p, start, 1e-9); })) throw new InvalidOperationException("its section does not start at one of its positions");
            foreach (double[] p in h.Positions)
                if (Math.Abs(frame.ToSketch(p)[1]) > 1e-9) throw new InvalidOperationException("its positions are not all on one flat face, which is not translated");

            HoleProfile hole = HoleProfile.From(section);
            JArr positions = new JArr();
            foreach (double[] p in h.Positions) positions.Add(Point(p));
            JObj feature = Feature(id, item, "hole").Add("hole_type", hole.Type).Add("positions", positions)
                .Add("direction", new JArr(Units.Clean(frame.Y[0]), Units.Clean(frame.Y[1]), Units.Clean(frame.Y[2]))).Add("diameter_mm", Units.MToMm(hole.Diameter));
            if (h.EndCondition == "swEndCondThroughAll") feature.Add("extent", new JObj().Add("type", "through_all"));
            else if (h.EndCondition != "swEndCondBlind") throw new InvalidOperationException("the end condition " + h.EndCondition + " is not translated");
            else
            {
                if (hole.Type != "simple" && hole.TipAngle != Math.PI) throw new InvalidOperationException("a " + hole.Type + " hole with a drill point is not translated");
                feature.Add("extent", new JObj().Add("type", "distance").Add("distance_mm", Units.MToMm(hole.Depth))).Add("tip_angle_deg", Units.RadToDeg(hole.TipAngle));
            }
            if (hole.Type == "counterbore") feature.Add("counterbore_diameter_mm", Units.MToMm(hole.HeadDiameter)).Add("counterbore_depth_mm", Units.MToMm(hole.HeadDepth));
            if (hole.Type == "countersink") feature.Add("countersink_diameter_mm", Units.MToMm(hole.HeadDiameter)).Add("countersink_angle_deg", Units.RadToDeg(hole.SinkAngle));
            if (_bodies.Targets(item.Name, h.Scoped, h.AutoScope, h.ScopeBodies) != null)
                throw new InvalidOperationException("it changes one of several bodies, which the model cannot say for a hole");
            if (h.Thread) _ctx.Warn(item.Name + ": the hole is exported without its thread");
            return feature;
        }

        // ---- sheet metal ----

        private JObj BaseFlange(TreeItem item, BaseFlangeData b, string id)
        {
            if (!_bodies.None) throw new InvalidOperationException("it is not the first shape of the part, which is not translated yet");
            // On a real part, "reverse" put the sheet on the side the sketch faces. The other setting was not seen yet.
            if (!b.Reversed) throw new InvalidOperationException("which side of its sketch the sheet is on is not confirmed for this setting yet");
            if (!b.UsesKFactor) throw new InvalidOperationException("its bends do not unfold by a K factor, which is not translated yet");
            if (!(b.Thickness > 0)) throw new InvalidOperationException("its thickness is not a positive length");
            SketchBuilder sketch = SketchOf(item);
            JArr profiles = sketch.DefaultProfiles();
            if (profiles.Count != 1) throw new InvalidOperationException("its sketch has more than one region, which is not translated");
            _bodies.Made(item.Name);
            _sheet = sketch.Frame;
            _thickness = b.Thickness;
            return Feature(id, item, "sheet_face").Add("sketch", sketch.Id).Add("profiles", profiles).Add("thickness_mm", Units.MToMm(b.Thickness))
                .Add("bend_radius_mm", Units.MToMm(b.BendRadius)).Add("k_factor", b.KFactor).Add("flip", false).Add("body_name", item.Name);
        }

        /// <summary>
        /// A flange that stands upright along the whole of one edge of the base flange. That is the one kind that was
        /// compared with a real part. Everything else is refused by its own reason.
        /// </summary>
        private JObj EdgeFlange(TreeItem item, EdgeFlangeData f, string id)
        {
            if (f.Odd != null) throw new InvalidOperationException(f.Odd);
            if (_sheet == null) throw new InvalidOperationException("its base flange is left out");
            if (f.Edges != 1) throw new InvalidOperationException("it has " + f.Edges + " edges, and how their corners meet is not translated yet");
            if (Math.Abs(f.Angle - Math.PI / 2) > 1e-9) throw new InvalidOperationException("its angle is not 90 degrees, which is not translated yet");
            if (f.LengthType != 1 || f.MeasuredFrom != 1) throw new InvalidOperationException("its length is not measured from the outer corner, which is not translated yet");
            if (f.Position != 1 || f.PositionOffset) throw new InvalidOperationException("it does not stand inside the outline of the sheet, which is not translated yet");
            double[] a = _sheet.ToSketch(f.EdgeStart), b = _sheet.ToSketch(f.EdgeEnd);
            if (Math.Abs(a[2] - _thickness) > 1e-9 || Math.Abs(b[2] - _thickness) > 1e-9) throw new InvalidOperationException("its edge is not on the front of the base flange, which is not translated yet");

            // SolidWorks draws the outline of the flange in a sketch, which can be edited to any shape.
            SketchData outline = null;
            foreach (TreeItem child in item.Children)
            {
                SketchData data = child.Data as SketchData;
                if (data == null) continue;
                if (outline != null) throw new InvalidOperationException("it uses more than one sketch");
                outline = data;
            }
            if (outline == null) throw new InvalidOperationException("the sketch of its outline was not found");
            SketchFrame frame = SketchFrame.FromModelToSketch(outline.ModelToSketch);
            double height = f.Length - _thickness;
            double[] top = Geo.Cross(_sheet.X, _sheet.Y);
            List<double[]> corners = new List<double[]> { f.EdgeStart, f.EdgeEnd, Above(f.EdgeStart, top, height), Above(f.EdgeEnd, top, height) };
            int lines = 0;
            foreach (SketchCurve c in outline.Curves)
            {
                if (c.Construction) continue;
                lines++;
                if (c.Kind != "swSketchLINE" || !IsCorner(corners, frame.ToPart(c.Start)) || !IsCorner(corners, frame.ToPart(c.End))) lines = 99;
            }
            if (lines != 4) throw new InvalidOperationException("its outline is not a plain rectangle along the whole edge, which is not translated yet");
            if (_bodies.Changed(item.Name, f.Body) != null && _bodies.Several) throw new InvalidOperationException("it changes one of several bodies, which is not translated yet");
            double[] middle = { (f.EdgeStart[0] + f.EdgeEnd[0]) / 2, (f.EdgeStart[1] + f.EdgeEnd[1]) / 2, (f.EdgeStart[2] + f.EdgeEnd[2]) / 2 };
            return Feature(id, item, "sheet_flange").Add("parameters", new JObj().Add("type", "edge").Add("name", item.Name).Add("edges", new JArr(Point(middle)))
                .Add("height", Units.MToMm(f.Length)).Add("angle", 90).Add("radius", Units.MToMm(f.BendRadius)).Add("position", "inside").Add("height_from", "outer")
                .Add("flip", false).Add("bend_relief_shape", "tear"));
        }

        private static double[] Above(double[] p, double[] way, double by) { return new[] { p[0] + way[0] * by, p[1] + way[1] * by, p[2] + way[2] * by }; }

        private static bool IsCorner(List<double[]> corners, double[] p) { return corners.Exists(delegate(double[] c) { return Geo.Close(c, p, 1e-9); }); }

        // ---- patterns ----

        private JObj Pattern(TreeItem item, PatternData p, string id)
        {
            if (p.Odd != null) throw new InvalidOperationException(p.Odd);
            if (p.Seeds.Count == 0) throw new InvalidOperationException("the features it copies were not found");
            JArr features = new JArr();
            foreach (int? seed in p.Seeds)
            {
                JObj source;
                if (!seed.HasValue || !_done.TryGetValue(seed.Value, out source)) throw new InvalidOperationException("a feature that it copies is left out");
                string kind = (string)source.Get("kind"), name = (string)source.Get("name");
                if (kind != "extrude" && kind != "revolve" && kind != "hole") throw new InvalidOperationException("it copies " + name + ", and copies of a " + kind + " are not translated yet");
                if ("new".Equals(source.Get("operation"))) throw new InvalidOperationException("it copies " + name + ", which makes a body of its own, and that is not translated yet");
                features.Add(name);
            }
            JObj parameters = new JObj().Add("features", features);
            bool circular = item.Type == "CirPattern";
            if (circular)
            {
                double[] axis = PatternPlaces.Unit(new double[] { p.AxisEnd[0] - p.AxisStart[0], p.AxisEnd[1] - p.AxisStart[1], p.AxisEnd[2] - p.AxisStart[2] });
                double step = PatternPlaces.Circular(p, axis);
                // SolidCraft spreads the copies over the whole turn at 360 degrees, and from one end to the other below that.
                double around = Math.Abs(step) * p.First, total = Math.Abs(around - 2 * Math.PI) < 1e-9 ? around : Math.Abs(step) * (p.First - 1);
                if (total > 2 * Math.PI + 1e-9) throw new InvalidOperationException("its copies go around more than once, which is not translated");
                if (total == around || total < 2 * Math.PI - 1e-9) total = Units.RadToDeg(total);
                else throw new InvalidOperationException("its last copy lies on the original, which is not translated");
                parameters.Add("axis", new JObj().Add("origin", Point(p.AxisStart)).Add("dir", new JArr(axis[0], axis[1], axis[2])))
                    .Add("count", p.First).Add("angle", total).Add("reversed", step < 0);
            }
            else
            {
                double[] first, second;
                PatternPlaces.Linear(p, out first, out second);
                // A pattern can use its second direction only.
                AddDirection(parameters, "1", first ?? second, first == null ? p.Second : p.First);
                if (first != null && second != null) AddDirection(parameters, "2", second, p.Second);
            }
            // The model does not name bodies for a pattern: a copy changes the same bodies as its original.
            JArr targets = _bodies.Targets(item.Name, p.Scoped, p.AutoScope, p.ScopeBodies);
            foreach (int? seed in p.Seeds)
                if (targets != null && Json.Write(targets, false) != Json.Write(_done[seed.Value].Get("targets"), false))
                    throw new InvalidOperationException("its copies do not change the same bodies as " + _done[seed.Value].Get("name") + ", which the model cannot say");
            return Feature(id, item, circular ? "circular_pattern" : "rectangular_pattern").Add("parameters", parameters.Add("join", true).Add("name", item.Name));
        }

        private static void AddDirection(JObj parameters, string which, double[] step, int count)
        {
            double[] dir = PatternPlaces.Unit(step);
            parameters.Add("dir" + which, new JArr(dir[0], dir[1], dir[2])).Add("count" + which, count)
                .Add("distance" + which, "count_spacing").Add("spacing" + which, Units.MToMm(PatternPlaces.Length(step)));
        }

        // ---- fillets and chamfers ----

        private JObj Fillet(TreeItem item, EdgeFeatureData f, string id)
        {
            JArr sets = new JArr();
            foreach (EdgePick edge in f.Edges)
            {
                if (!(edge.Radius > 0)) throw new InvalidOperationException("the radius of an edge is not a positive length");
                sets.Add(new JObj().Add("radius_mm", Units.MToMm(edge.Radius)).Add("edges", new JArr(new JObj().Add("point", Point(edge.Middle)))));
            }
            string body = BodyOf(item, f);
            // In an assembly another part can have an edge at the same place, so the body is named whenever it is known.
            JObj feature = Feature(id, item, "fillet").Add("tangent_chain", f.AlongTangents).Add("edge_sets", sets);
            return body == null ? feature : feature.Add("body", body);
        }

        private JObj Chamfer(TreeItem item, EdgeFeatureData c, string id)
        {
            bool even = c.ChamferType == "swChamferAngleDistance" ? Math.Abs(c.Angle - Math.PI / 4) < 1e-9
                : c.ChamferType == "swChamferDistanceDistance" ? c.Distance == c.OtherDistance : c.ChamferType == "swChamferEqualDistance";
            if (!even) throw new InvalidOperationException("its two sides are not known to be equal (" + c.ChamferType + "), which is not translated yet");
            if (!(c.Distance > 0)) throw new InvalidOperationException("its distance is not a positive length");
            JArr edges = new JArr();
            foreach (EdgePick edge in c.Edges)
            {
                if (c.AlongTangents && edge.GoesOn) throw new InvalidOperationException("it goes on along edges that were not picked, which the model cannot say");
                edges.Add(Point(edge.Middle));
            }
            if (BodyOf(item, c) != null && _bodies.Several) throw new InvalidOperationException("it changes one of several bodies, which the model cannot say for a chamfer");
            return Feature(id, item, "chamfer").Add("distance_mm", Units.MToMm(c.Distance)).Add("edges", edges);
        }

        /// <summary>The body whose edges are picked, or null when it is not known for certain.</summary>
        private string BodyOf(TreeItem item, EdgeFeatureData f)
        {
            if (f.Odd != null) throw new InvalidOperationException(f.Odd);
            if (f.Edges.Count == 0) throw new InvalidOperationException("it has no picked edges");
            foreach (EdgePick edge in f.Edges) if (edge.Body != f.Edges[0].Body) throw new InvalidOperationException("it changes several bodies at once");
            return _bodies.Changed(item.Name, f.Edges[0].Body);
        }

        private static JArr Point(double[] p) { return new JArr(Units.MToMm(p[0]), Units.MToMm(p[1]), Units.MToMm(p[2])); }
    }
}
