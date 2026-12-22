using System;
using System.Collections.Generic;
using Dutchman.Export;

namespace Dutchman.Export.Tests
{
    /// <summary>A tiny test runner, so CI and a computer with SolidWorks need no test framework.</summary>
    public static class Program
    {
        private static int _passed;
        private static int _failed;

        public static int Main()
        {
            UnitTests();
            JsonTests();
            DimensionTests();
            GlobalVariableTests();
            TypeNameTests();
            TimelineTests();
            RolledBackTests();
            ExtrudeFeatureTests();
            RevolveFeatureTests();
            EdgeFeatureTests();
            HoleFeatureTests();
            PatternTests();
            SweepAndShellTests();
            ModuleProgramTests();
            AssemblyTests();
            SheetMetalTests();
            RootTests();
            DesignFileTests();
            FrameTests();
            SketchTests();
            RegionTests();
            ExtentTests();
            BodyTests();
            Console.WriteLine(_passed + " passed, " + _failed + " failed");
            return _failed == 0 ? 0 : 1;
        }

        private static void Check(bool condition, string what)
        {
            if (condition) { _passed++; return; }
            _failed++;
            Console.Error.WriteLine("FAIL: " + what);
        }

        private static void Near(double actual, double expected, string what)
        {
            Check(Math.Abs(actual - expected) < 1e-9, what + ": expected " + expected + " got " + actual);
        }

        private static string W(object v) { return Json.Write(v, false); }

        private static void UnitTests()
        {
            Near(Units.MToMm(0.0254), 25.4, "m to mm");
            Near(Units.RadToDeg(Math.PI), 180, "rad to deg");
            Check(W(Units.MToMm(0.1 + 0.2)) == "300", "floating point noise is removed");
            Check(W(Units.MToMm(-0.0)) == "0", "no negative zero");
        }

        private static void JsonTests()
        {
            JObj o = new JObj().Add("b", 1).Add("a", new JArr(1.5, "x\"\\\n", true, null));
            Check(W(o) == "{\"b\":1,\"a\":[1.5,\"x\\\"\\\\\\n\",true,null]}", "keys keep their order and strings are escaped: " + W(o));
            try { Json.Number(double.NaN); Check(false, "NaN is refused"); }
            catch (ArgumentException) { Check(true, "NaN is refused"); }
        }

        private static void DimensionTests()
        {
            string p = W(Parameters.Dimension("D1@Sketch1@Part1.SLDPRT", "length", 0.04));
            Check(p == "{\"name\":\"D1@Sketch1\",\"kind\":\"model\",\"expression\":\"40 mm\",\"unit\":\"mm\",\"quantity\":\"length\",\"value\":40}", "length: " + p);
            p = W(Parameters.Dimension("D2@Sketch1@Part1.SLDPRT", "angle", Math.PI / 4));
            Check(p.Contains("\"expression\":\"45 deg\"") && p.Contains("\"value\":45"), "angle: " + p);
            p = W(Parameters.Dimension("D1@LPattern1@Part1.SLDPRT", "unitless", 4));
            Check(p.Contains("\"expression\":\"4\"") && p.Contains("\"unit\":\"\""), "count: " + p);
            Check(Parameters.DimensionName("Depth") == "Depth", "a name without a feature is kept");
        }

        private static JObj Variable(string equation)
        {
            string why;
            JObj p = Parameters.GlobalVariable(equation, out why);
            Check((p == null) == !string.IsNullOrEmpty(why), "a variable is read, or left out with a reason: " + equation);
            return p;
        }

        private static void GlobalVariableTests()
        {
            string p = W(Variable("\"Wall\" = 3mm"));
            Check(p == "{\"name\":\"Wall\",\"kind\":\"user\",\"expression\":\"3 mm\",\"unit\":\"mm\",\"quantity\":\"length\",\"value\":3}", "length variable: " + p);
            p = W(Variable("\"Width\"= 1.5 in"));
            Check(p.Contains("\"expression\":\"1.5 in\"") && p.Contains("\"value\":38.1"), "inches become mm: " + p);
            p = W(Variable("\"Tilt\"=30deg"));
            Check(p.Contains("\"quantity\":\"angle\"") && p.Contains("\"value\":30"), "angle variable: " + p);
            p = W(Variable("\"Count\" = 4"));
            Check(p.Contains("\"quantity\":\"unitless\"") && p.Contains("\"value\":4"), "plain number: " + p);
            foreach (string unread in new[] { "\"A\" = \"Wall\" * 2", "\"A\" = 1 + 2", "\"A\" = 3 furlong", "\"A\" = 1,5", "\"A\" = ", "nonsense", null })
                Check(Variable(unread) == null, "left out: " + unread);
            Check(Parameters.EquationTarget("\"D1@Sketch1\" = \"Wall\" / 2") == "D1@Sketch1", "an equation names what it sets");
        }

        private static void TypeNameTests()
        {
            Check(Timeline.TypeName("Fillet", delegate { throw new InvalidOperationException(); }) == "Fillet", "GetTypeName is asked only for ICE");
            Check(Timeline.TypeName("ICE", delegate { return "Extrusion"; }) == "Extrusion", "an Instant3D feature gives its real type");
            Check(Timeline.TypeName("ICE", delegate { return ""; }) == "ICE", "an unknown real type keeps ICE");
        }

        private static TreeItem Item(int id, string name, string type, params TreeItem[] children)
        {
            TreeItem item = new TreeItem { Id = id, Name = name, Type = type };
            item.Children.AddRange(children);
            return item;
        }

        private static string Names(JArr timeline)
        {
            List<string> names = new List<string>();
            foreach (JObj item in timeline) names.Add((string)item.Get("name"));
            return string.Join(",", names.ToArray());
        }

        private static void TimelineTests()
        {
            TreeItem suppressed = Item(9, "Fillet1", "Fillet");
            suppressed.Suppressed = true;
            TreeItem broken = Item(10, "Bad1", "Shell");
            broken.Problem = "no answer";
            List<TreeItem> tree = new List<TreeItem>
            {
                Item(1, "Comments", "CommentsFolder"),
                Item(2, "Front Plane", "RefPlane"),
                Item(3, "Origin", "OriginProfileFeature"),
                Item(5, "Boss-Extrude1", "Extrusion", Item(4, "Sketch1", "ProfileFeature")),
                Item(4, "Sketch1", "ProfileFeature"),
                Item(6, "Plane1", "RefPlane"),
                Item(7, "Folder1", "FtrFolder", Item(8, "Cut-Extrude1", "Cut", Item(4, "Sketch1", "ProfileFeature"), Item(20, "Note1", "Odd"))),
                suppressed,
                broken,
                Item(11, "Mystery1", "NeverSeenBefore")
            };
            ExportContext ctx = new ExportContext();
            JArr timeline = Timeline.Build(tree, "Default", ctx);
            Check(Names(timeline) == "Sketch1,Boss-Extrude1,Plane1,Cut-Extrude1,Fillet1,Bad1,Mystery1", "tree order; each sketch once, before its first use: " + Names(timeline));
            Check(string.Join(",", ctx.NotFeatures) == "Comments (CommentsFolder),Front Plane (RefPlane),Origin (OriginProfileFeature),Folder1 (FtrFolder)", "items that are not features are named: " + string.Join(",", ctx.NotFeatures));
            Check(ctx.Warnings.Count == 1 && ctx.Warnings[0].Contains("Note1 (Odd)"), "a part of a feature that is not a sketch is named");
            JObj first = (JObj)timeline[0];
            Check(W(first) == "{\"id\":\"t1\",\"name\":\"Sketch1\",\"kind\":\"unsupported\",\"suppressed\":false,\"fusion_type\":\"ProfileFeature\",\"source_type\":\"ProfileFeature\",\"reason\":\"" + Timeline.NotReadYet + "\"}", "entry: " + W(first));
            JObj off = (JObj)timeline[4];
            Check((bool)off.Get("suppressed") && (string)off.Get("reason") == "suppressed in configuration Default", "a suppressed feature is listed as such");
            Check((string)((JObj)timeline[5]).Get("reason") == "could not be read: no answer", "an unreadable feature gives its reason");
            JArr unnumbered = Timeline.Build(new List<TreeItem> { new TreeItem { Name = "A", Type = "X" }, new TreeItem { Name = "A", Type = "X" } }, "Default", new ExportContext());
            Check(unnumbered.Count == 2, "features without a number are never merged");
            JArr noOrigin = Timeline.Build(new List<TreeItem> { Item(1, "Plane1", "RefPlane") }, "Default", new ExportContext());
            Check(noOrigin.Count == 1, "without an origin no plane is taken for a built-in one");
            ExportContext notes = new ExportContext();
            JArr none = Timeline.Build(new List<TreeItem> { Item(1, "Annotations", "DetailCabinet", Item(17, "Notes", "NotesAreaFtrFolder"), Item(18, "Notes1___EndTag___", "NotesAreaFtrFolder")) }, "Default", notes);
            Check(none.Count == 0 && notes.NotFeatures.Count == 3, "the folders inside Annotations are not features");
        }

        // ---- whole features ----

        private static SketchCurve Line(double x1, double y1, double x2, double y2)
        {
            return new SketchCurve { Kind = "swSketchLINE", Start = new[] { x1, y1 }, End = new[] { x2, y2 } };
        }

        /// <summary>A 40 x 20 mm rectangle on the front plane, with its corner in the origin.</summary>
        private static TreeItem Rectangle(int id)
        {
            SketchData data = new SketchData { ModelToSketch = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 } };
            data.Curves.AddRange(new[] { Line(0, 0, 0.04, 0), Line(0.04, 0, 0.04, 0.02), Line(0.04, 0.02, 0, 0.02), Line(0, 0.02, 0, 0) });
            TreeItem item = Item(id, "Sketch" + id, "ProfileFeature");
            item.Data = data;
            return item;
        }

        private static TreeItem Extrude(int id, string name, string type, Action<ExtrudeData> change)
        {
            TreeItem item = Item(id, name, type, Rectangle(id + 100));
            ExtrudeData data = new ExtrudeData
            {
                IsBase = type == "Extrusion", IsBoss = type == "Boss", Merge = type == "Cut", Start = "swStartSketchPlane",
                First = new ExtrudeSide { EndCondition = "swEndCondBlind", Depth = 0.01 }
            };
            if (change != null) change(data);
            item.Data = data;
            return item;
        }

        /// <summary>The last feature of a part, as the model has it.</summary>
        private static JObj Last(params TreeItem[] tree)
        {
            JArr timeline = Timeline.Build(tree, "Default", new ExportContext());
            return (JObj)timeline[timeline.Count - 1];
        }

        private static void ExtrudeFeatureTests()
        {
            TreeItem block = Extrude(1, "Block", "Extrusion", null);
            string s = W(Last(block));
            Check(s == "{\"id\":\"t2\",\"name\":\"Block\",\"kind\":\"extrude\",\"suppressed\":false,\"sketch\":\"t1\",\"profiles\":[{\"loops\":[{\"outer\":true,\"curves\":[\"l1\",\"l2\",\"l3\",\"l4\"]}]}],\"operation\":\"new\",\"extent\":{\"type\":\"distance\",\"distance_mm\":10,\"direction\":\"positive\"},\"taper_deg\":0,\"body_name\":\"Block\"}", "block: " + s);
            s = W(Last(block, Extrude(2, "Cut1", "Cut", null)));
            Check(s.Contains("\"operation\":\"cut\"") && s.Contains("\"direction\":\"negative\"") && !s.Contains("targets"), "a cut goes against the normal: " + s);
            s = W(Last(block, Extrude(2, "Cut1", "Cut", delegate(ExtrudeData e) { e.Reversed = true; })));
            Check(s.Contains("\"direction\":\"positive\""), "a reversed cut goes along it: " + s);
            s = W(Last(block, Extrude(2, "Boss1", "Boss", delegate(ExtrudeData e) { e.Merge = true; })));
            Check(s.Contains("\"operation\":\"join\"") && !s.Contains("body_name"), "a merged boss joins: " + s);
            s = W(Last(Extrude(1, "Block", "Extrusion", delegate(ExtrudeData e) { e.First.Draft = true; e.First.DraftAngle = Math.PI / 36; })));
            Check(s.Contains("\"taper_deg\":-5"), "an inward draft is negative: " + s);
            s = W(Last(Extrude(1, "Block", "Extrusion", delegate(ExtrudeData e)
            {
                e.Reversed = true;
                e.First.Draft = e.First.DraftOutward = true;
                e.First.DraftAngle = Math.PI / 36;
                e.Second = new ExtrudeSide { EndCondition = "swEndCondBlind", Depth = 0.03 };
            })));
            Check(s.Contains("\"distance_mm\":30,\"distance2_mm\":10") && s.Contains("\"taper_deg\":0,\"taper2_deg\":5"), "each side keeps its own depth and draft: " + s);

            TreeItem second = Extrude(2, "Block2", "Boss", null);
            Action<ExtrudeData> onBlock = delegate(ExtrudeData e) { e.Scoped = true; e.ScopeBodies.Add("Block"); };
            s = W(Last(block, second, Extrude(3, "Cut1", "Cut", onBlock)));
            Check(s.Contains("\"targets\":[\"Block\"]"), "a picked body is named: " + s);
            s = W(Last(block, second, Extrude(3, "Cut1", "Cut", onBlock), Extrude(4, "Cut2", "Cut", delegate(ExtrudeData e) { e.Scoped = true; e.ScopeBodies.Add("Cut1"); })));
            Check(s.Contains("\"targets\":[\"Block\"]"), "SolidWorks renames a body after its last feature, SolidCraft does not: " + s);
            s = Reason(Last(block, second, Item(9, "Odd1", "Odd"), Extrude(3, "Cut1", "Cut", onBlock)));
            Check(s.Contains("Odd1 is left out"), "after a feature that is left out, a picked body is not certain: " + s);

            foreach (KeyValuePair<string, Action<ExtrudeData>> refused in new Dictionary<string, Action<ExtrudeData>>
            {
                { "thin", delegate(ExtrudeData e) { e.Thin = true; } },
                { "picked contours", delegate(ExtrudeData e) { e.PickedContours = 1; } },
                { "swStartOffset", delegate(ExtrudeData e) { e.Start = "swStartOffset"; } },
                { "straight out", delegate(ExtrudeData e) { e.PickedDirection = true; } },
                { "outside", delegate(ExtrudeData e) { e.FlipSideToCut = true; } },
                { "swEndCondUpToNext", delegate(ExtrudeData e) { e.First.EndCondition = "swEndCondUpToNext"; } },
                { "through all", delegate(ExtrudeData e) { e.First.EndCondition = "swEndCondThroughAll"; } },
                { "adds or cuts", delegate(ExtrudeData e) { e.IsBase = false; } }
            })
            {
                s = Reason(Last(Extrude(1, "Block", "Extrusion", refused.Value)));
                Check(s.Contains(refused.Key), "left out with its reason, " + refused.Key + ": " + s);
            }
            TreeItem odd = Extrude(1, "Block", "Extrusion", null);
            ((SketchData)odd.Children[0].Data).Curves[0].Kind = "swSketchSPLINE";
            JArr timeline = Timeline.Build(new[] { odd }, "Default", new ExportContext());
            Check(Reason((JObj)timeline[0]).Contains("swSketchSPLINE") && Reason((JObj)timeline[1]).Contains("Sketch101, is left out"), "a sketch with an unknown curve is left out, and so is what uses it");
        }

        private static TreeItem Revolve(double[] axisStart, double[] axisEnd, Action<RevolveData> change)
        {
            TreeItem item = Item(1, "Revolve1", "Revolution", Rectangle(101));
            RevolveData data = new RevolveData { IsBoss = true, FirstAngle = 2 * Math.PI, AxisStart = axisStart, AxisEnd = axisEnd };
            if (change != null) change(data);
            item.Data = data;
            return item;
        }

        private static void RevolveFeatureTests()
        {
            double[] zero = { 0, 0, 0 };
            string s = W(Last(Revolve(zero, new[] { 0, 0.01, 0 }, null)));
            Check(s.Contains("\"axis\":{\"type\":\"sketch_line\",\"entity\":\"l4\"},\"angle_deg\":360,\"operation\":\"new\""), "a line of the sketch is the axis: " + s);
            TreeItem away = Revolve(zero, new[] { 0, -5.0, 0 }, null);
            foreach (SketchCurve c in ((SketchData)away.Children[0].Data).Curves) { c.Start[0] += 0.01; c.End[0] += 0.01; }
            s = W(Last(away));
            Check(s.Contains("\"axis\":{\"type\":\"sketch_axis\",\"axis\":\"y\"}"), "the sketch's own y axis: " + s);
            s = Reason(Last(Revolve(zero, new[] { 0.01, 0.01, 0 }, null)));
            Check(s.Contains("not a line of its sketch"), "any other axis: " + s);
            s = Reason(Last(Revolve(zero, new[] { 0, 0, 0.01 }, null)));
            Check(s.Contains("not in the plane"), "an axis that leaves the sketch: " + s);
            s = Reason(Last(Revolve(zero, new[] { 0, 0.01, 0 }, delegate(RevolveData r) { r.FirstAngle = 1; })));
            Check(s.Contains("full turn"), "a part of a turn: " + s);
        }

        private static TreeItem Edges(string type, Action<EdgeFeatureData> change, params EdgePick[] edges)
        {
            TreeItem item = Item(50, type + "1", type);
            EdgeFeatureData data = new EdgeFeatureData { AlongTangents = true, ChamferType = "swChamferAngleDistance", Angle = Math.PI / 4, Distance = 0.002 };
            data.Edges.AddRange(edges);
            if (change != null) change(data);
            item.Data = data;
            return item;
        }

        private static EdgePick Edge(string body, double x, double radius)
        {
            return new EdgePick { Body = body, Middle = new[] { x, 0, 0.005 }, Radius = radius };
        }

        private static void EdgeFeatureTests()
        {
            TreeItem block = Extrude(1, "Block", "Extrusion", null), second = Extrude(2, "Block2", "Boss", null);
            string s = W(Last(block, Edges("Fillet", null, Edge("Block", 0, 0.001), Edge("Block", 0.04, 0.002))));
            Check(s.Contains("\"tangent_chain\":true,\"edge_sets\":[{\"radius_mm\":1,\"edges\":[{\"point\":[0,0,5]}]},{\"radius_mm\":2,\"edges\":[{\"point\":[40,0,5]}]}],\"body\":\"Block\"}"), "a radius for each edge: " + s);
            s = W(Last(block, second, Edges("Fillet", null, Edge("Block", 0, 0.001))));
            Check(s.Contains("\"body\":\"Block\""), "with several bodies the fillet's body is named: " + s);
            s = Reason(Last(block, Edges("Fillet", delegate(EdgeFeatureData f) { f.Odd = "it varies"; }, Edge("Block", 0, 0.001))));
            Check(s == "it varies", "an odd fillet: " + s);
            s = Reason(Last(block, second, Edges("Fillet", null, Edge("Block", 0, 0.001), Edge("Block2", 0, 0.001))));
            Check(s.Contains("several bodies"), "a fillet on two bodies: " + s);
            s = W(Last(block, Edges("Chamfer", null, Edge("Block", 0, 0))));
            Check(s.Contains("\"kind\":\"chamfer\",\"suppressed\":false,\"distance_mm\":2,\"edges\":[[0,0,5]]"), "45 degrees is an even chamfer: " + s);
            s = Reason(Last(block, Edges("Chamfer", delegate(EdgeFeatureData c) { c.Angle = 1; }, Edge("Block", 0, 0))));
            Check(s.Contains("two sides"), "an uneven chamfer: " + s);
            EdgePick smooth = Edge("Block", 0, 0);
            smooth.GoesOn = true;
            s = Reason(Last(block, Edges("Chamfer", null, smooth)));
            Check(s.Contains("goes on"), "a chamfer that runs on along tangent edges: " + s);
        }

        /// <summary>A hole at (10, 10) on top of a 10 mm block, drilled down, with the half section that the points outline.</summary>
        private static TreeItem Hole(Action<HoleData> change, params double[] outline)
        {
            SketchData section = new SketchData { ModelToSketch = new double[] { 0, 0, 1, -1, 0, 0, 0, -1, 0, 0.01, 0.01, -0.01, 1 } };
            for (int i = 0; i < outline.Length; i += 2)
            {
                int k = (i + 2) % outline.Length;
                section.Curves.Add(Line(outline[i] / 1000, outline[i + 1] / 1000, outline[k] / 1000, outline[k + 1] / 1000));
            }
            TreeItem positions = Item(60, "Sketch3", "ProfileFeature"), profile = Item(61, "Sketch2", "ProfileFeature");
            positions.Data = new SketchData { ModelToSketch = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, -0.01, 1 } };
            profile.Data = section;
            HoleData hole = new HoleData { EndCondition = "swEndCondBlind" };
            hole.Positions.Add(new[] { 0.01, 0.01, 0.01 });
            if (change != null) change(hole);
            TreeItem item = Item(62, "Hole1", "HoleWzd", positions, profile);
            item.Data = hole;
            return item;
        }

        private static void HoleFeatureTests()
        {
            TreeItem block = Extrude(1, "Block", "Extrusion", null);
            string s = W(Last(block, Hole(delegate(HoleData h) { h.EndCondition = "swEndCondThroughAll"; h.Positions.Add(new[] { 0.03, 0.01, 0.01 }); }, 0, 0, 2.5, 0, 2.5, 10, 0, 10)));
            Check(s.Contains("\"hole_type\":\"simple\",\"positions\":[[10,10,10],[30,10,10]],\"direction\":[0,0,-1],\"diameter_mm\":5,\"extent\":{\"type\":\"through_all\"}"), "through hole at two places: " + s);
            s = W(Last(block, Hole(null, 0, 0, 2, 0, 2, 6, 0, 8)));
            Check(s.Contains("\"distance_mm\":6}") && s.Contains("\"tip_angle_deg\":90"), "a drill point is not part of the depth: " + s);
            s = W(Last(block, Hole(null, 0, 0, 4, 0, 4, 3, 2, 3, 2, 8, 0, 8)));
            Check(s.Contains("\"counterbore\"") && s.Contains("\"diameter_mm\":4") && s.Contains("\"distance_mm\":8") && s.Contains("\"counterbore_diameter_mm\":8,\"counterbore_depth_mm\":3"), "counterbore: " + s);
            s = W(Last(block, Hole(null, 0, 0, 4, 0, 2, 2, 2, 8, 0, 8)));
            Check(s.Contains("\"countersink_diameter_mm\":8,\"countersink_angle_deg\":90") && s.Contains("\"tip_angle_deg\":180"), "countersink with a flat floor: " + s);
            s = Reason(Last(block, Hole(null, 0, 0, 4, 0, 2, 2, 2, 8, 3, 9, 0, 9)));
            Check(s.Contains("its section"), "any other section: " + s);
            s = Reason(Last(block, Hole(delegate(HoleData h) { h.Positions[0][0] = 0.02; }, 0, 0, 2, 0, 2, 6, 0, 6)));
            Check(s.Contains("does not start"), "a section away from the positions: " + s);
            s = Reason(Last(block, Hole(delegate(HoleData h) { h.Positions.Add(new[] { 0.03, 0.01, 0.005 }); }, 0, 0, 2, 0, 2, 6, 0, 6)));
            Check(s.Contains("one flat face"), "positions at different heights: " + s);
            ExportContext ctx = new ExportContext();
            Timeline.Build(new[] { block, Hole(delegate(HoleData h) { h.Thread = true; }, 0, 0, 2, 0, 2, 6, 0, 6) }, "Default", ctx);
            Check(ctx.Warnings.Count == 1 && ctx.Warnings[0].Contains("Hole1") && ctx.Warnings[0].Contains("thread"), "a thread that is left out is named");
        }

        private static double[] Moved(double x, double y) { return new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, x, y, 0, 1 }; }

        /// <summary>Turned counter-clockwise around an upright axis through (0.02, 0.01).</summary>
        private static double[] Turned(double deg)
        {
            double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            return new double[] { c, s, 0, -s, c, 0, 0, 0, 1, 0.02 - 0.02 * c + 0.01 * s, 0.01 - 0.02 * s - 0.01 * c, 0, 1 };
        }

        private static TreeItem Pattern(string type, int first, int second, params double[][] places)
        {
            PatternData p = new PatternData { First = first, Second = second };
            if (type == "CirPattern") { p.AxisStart = new[] { 0.02, 0.01, 0 }; p.AxisEnd = new[] { 0.02, 0.01, 0.05 }; }
            p.Seeds.Add(62);
            p.Transforms.AddRange(places);
            TreeItem item = Item(70, "Pattern1", type);
            item.Data = p;
            return item;
        }

        private static void PatternTests()
        {
            TreeItem block = Extrude(1, "Block", "Extrusion", null);
            TreeItem hole = Hole(null, 0, 0, 2, 0, 2, 6, 0, 6);
            string s = W(Last(block, hole, Pattern("LPattern", 2, 3, Moved(0, 0), Moved(0, 0.005), Moved(0, 0.01), Moved(-0.02, 0), Moved(-0.02, 0.005), Moved(-0.02, 0.01))));
            Check(s.Contains("\"features\":[\"Hole1\"],\"dir1\":[-1,0,0],\"count1\":2,\"distance1\":\"count_spacing\",\"spacing1\":20,\"dir2\":[0,1,0],\"count2\":3,\"distance2\":\"count_spacing\",\"spacing2\":5"), "grid: " + s);
            s = W(Last(block, hole, Pattern("LPattern", 1, 2, Moved(0, 0), Moved(0, 0.005))));
            Check(s.Contains("\"dir1\":[0,1,0],\"count1\":2") && !s.Contains("dir2"), "only the second direction: " + s);
            s = Reason(Last(block, hole, Pattern("LPattern", 3, 1, Moved(0, 0), Moved(0.01, 0), Moved(0.03, 0))));
            Check(s.Contains("evenly"), "uneven row: " + s);
            s = Reason(Last(block, hole, Pattern("LPattern", 3, 1, Moved(0, 0), Moved(0.01, 0))));
            Check(s.Contains("could not all be read"), "a missing place: " + s);

            s = W(Last(block, hole, Pattern("CirPattern", 4, 1, Turned(0), Turned(90), Turned(180), Turned(270))));
            Check(s.Contains("\"axis\":{\"origin\":[20,10,0],\"dir\":[0,0,1]},\"count\":4,\"angle\":360,\"reversed\":false"), "full turn: " + s);
            s = W(Last(block, hole, Pattern("CirPattern", 3, 1, Turned(0), Turned(-30), Turned(-60))));
            Check(s.Contains("\"count\":3,\"angle\":60,\"reversed\":true"), "part of a turn, clockwise: " + s);
            s = W(Last(block, hole, Pattern("CirPattern", 2, 1, Turned(0), Turned(180))));
            Check(s.Contains("\"count\":2,\"angle\":360"), "two opposite each other: " + s);
            s = Reason(Last(block, hole, Pattern("CirPattern", 3, 1, Turned(0), Turned(30), Turned(90))));
            Check(s.Contains("evenly"), "uneven turn: " + s);
            s = Reason(Last(block, hole, Pattern("CirPattern", 2, 1, Turned(0), Moved(0.01, 0))));
            Check(s.Contains("evenly"), "a circular pattern that moves: " + s);

            s = Reason(Last(block, Pattern("LPattern", 2, 1, Moved(0, 0), Moved(0.01, 0))));
            Check(s.Contains("left out"), "copies of a feature that is not in the model: " + s);
            TreeItem ofBlock = Pattern("LPattern", 2, 1, Moved(0, 0), Moved(0.01, 0));
            ((PatternData)ofBlock.Data).Seeds[0] = block.Id;
            s = Reason(Last(block, ofBlock));
            Check(s.Contains("body of its own"), "copies of a feature that makes a body: " + s);
        }

        // The profile lies on the YZ plane, so the path has to start at x = 0.
        private static TreeItem Sweep(Action<SectionFeatureData> change, params SketchCurve[] path)
        {
            TreeItem profile = Item(81, "Profile", "ProfileFeature"), way = Item(82, "Path", "ProfileFeature");
            SketchData circle = new SketchData { ModelToSketch = new double[] { 0, 0, 1, 1, 0, 0, 0, 1, 0, 0, 0, 0, 1 } };
            circle.Curves.Add(new SketchCurve { Kind = "swSketchARC", Circle = true, Center = new[] { 0.0, 0, 0 }, Radius = 0.002, Start = new[] { 0.002, 0, 0 }, End = new[] { 0.002, 0, 0 } });
            profile.Data = circle;
            SketchData line = new SketchData { ModelToSketch = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1 } };
            line.Curves.AddRange(path);
            way.Data = line;
            SectionFeatureData s = new SectionFeatureData { IsBoss = true, Merge = true, Scoped = true, Path = 82 };
            s.Sections.Add(81);
            if (change != null) change(s);
            TreeItem item = Item(83, "Sweep1", "Sweep", profile, way);
            item.Data = s;
            return item;
        }

        private static SketchData Round(double height, double radius)
        {
            SketchData s = new SketchData { ModelToSketch = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, -height, 1 } };
            s.Curves.Add(new SketchCurve { Kind = "swSketchARC", Circle = true, Center = new[] { 0.0, 0, 0 }, Radius = radius, Start = new[] { radius, 0, 0 }, End = new[] { radius, 0, 0 } });
            return s;
        }

        private static void SweepAndShellTests()
        {
            // The curves come in another order than the path runs, and the arc turns counter-clockwise from (30, 0) to (40, 10).
            SketchCurve arc = new SketchCurve { Kind = "swSketchARC", Center = new[] { 0.03, 0.01, 0 }, Radius = 0.01, Start = new[] { 0.03, 0, 0 }, End = new[] { 0.04, 0.01, 0 }, Turn = 1 };
            string s = W(Last(Sweep(null, arc, Line(0.04, 0.03, 0.04, 0.01), Line(0, 0, 0.03, 0))));
            Check(s.Contains("\"path\":[\"l2\",\"a1\",\"l1\"],\"orientation\":\"perpendicular\",\"operation\":\"new\"") && s.Contains("\"body_name\":\"Sweep1\""), "sweep: " + s);
            s = Reason(Last(Sweep(null, Line(0, 0, 0.03, 0), Line(0.03, 0, 0.03, 0.02))));
            Check(s.Contains("sharp corner"), "a corner in the path: " + s);
            s = Reason(Last(Sweep(null, Line(0, 0, 0.03, 0.03))));
            Check(s.Contains("right angle"), "a slanted start: " + s);
            s = Reason(Last(Sweep(null, Line(0.01, 0, 0.03, 0))));
            Check(s.Contains("does not start on the plane"), "a path that starts elsewhere: " + s);
            s = Reason(Last(Sweep(null, Line(0, 0, 0.03, 0), Line(0.04, 0, 0.05, 0))));
            Check(s.Contains("unbroken"), "a broken path: " + s);
            s = Reason(Last(Sweep(delegate(SectionFeatureData d) { d.Path = 99; }, Line(0, 0, 0.03, 0))));
            Check(s.Contains("path is left out"), "a path that is not a sketch in the model: " + s);
            s = Reason(Last(Sweep(delegate(SectionFeatureData d) { d.Odd = "twisted"; }, Line(0, 0, 0.03, 0))));
            Check(s.Contains("twisted"), "what the reader refuses: " + s);

            // A loft from the circle to another one, 30 mm away.
            TreeItem first = Item(81, "First", "ProfileFeature"), second = Item(84, "Second", "ProfileFeature"), loft = Item(85, "Loft1", "Blend", first, second);
            first.Data = Round(0, 0.002);
            second.Data = Round(0.03, 0.004);
            SectionFeatureData l = new SectionFeatureData { IsBoss = true, Merge = true, Scoped = true };
            l.Sections.Add(81);
            l.Sections.Add(84);
            loft.Data = l;
            s = W(Last(loft));
            Check(s.Contains("\"sections\":[{\"sketch\":\"t1\"") && s.Contains("\"operation\":\"new\",\"body_name\":\"Loft1\""), "loft: " + s);
            l.Sections.Add(81);
            Check(Reason(Last(loft)).Contains("3 sections"), "a loft through three sections");

            TreeItem block = Extrude(1, "Block", "Extrusion", null), shell = Item(90, "Shell1", "Shell");
            ShellData data = new ShellData { Thickness = 0.0015, Body = "Block" };
            data.Faces.Add(new[] { 0.01, 0.005, 0.01 });
            shell.Data = data;
            s = W(Last(block, shell));
            Check(s.Contains("\"thickness_mm\":1.5,\"direction\":\"inside\",\"faces\":[[10,5,10]]"), "shell: " + s);
            data.Direction = 1;
            Check(Reason(Last(block, shell)).Contains("inward"), "a shell in another direction");
            data.Direction = 0;
            data.OtherThicknesses = 1;
            Check(Reason(Last(block, shell)).Contains("thickness of their own"), "a shell with several thicknesses");
        }

        private static void ModuleProgramTests()
        {
            Check(ModuleProgram.Quote("a b") == "\"a b\"", "an argument with a space");
            Check(ModuleProgram.Quote("C:\\out folder\\") == "\"C:\\out folder\\\\\"", "a folder that ends with a backslash: " + ModuleProgram.Quote("C:\\out folder\\"));
            Check(ModuleProgram.Quote("a\\\"b") == "\"a\\\\\\\"b\"", "a quote after a backslash: " + ModuleProgram.Quote("a\\\"b"));

            ExportResult r = new ExportResult { ModelPath = "P.model.json" };
            string s = r.Summary();
            Check(s.StartsWith("There is no SolidCraft design yet.") && !s.Contains("Script:") && !s.Contains("Checked"), "only a model: " + s);
            r.DesignPath = "P.sc";
            r.Matches = false;
            for (int i = 0; i < 25; i++) r.Messages.Add("message " + i);
            s = r.Summary();
            Check(s.StartsWith("Open this design in SolidCraft: P.sc") && s.Contains("do NOT match") && s.Contains("and 5 more") && !s.Contains("message 20"), "a design that does not match: " + s);
        }

        private static void AssemblyTests()
        {
            // A quarter turn counter-clockwise around z, then moved. SolidWorks writes it for points as rows.
            double[] turned = { 0, 1, 0, -1, 0, 0, 0, 0, 1, 0.01, 0.02, 0.03, 1, 0, 0, 0 };
            Check(W(AssemblyBuilder.Matrix(turned)) == "[0,-1,0,10,1,0,0,20,0,0,1,30]", "a place is turned over for columns: " + W(AssemblyBuilder.Matrix(turned)));
            try { AssemblyBuilder.Matrix(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, -1, 0, 0, 0, 1 }); Check(false, "a mirrored place is refused"); }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("plain rotation"), "a mirrored place is refused"); }

            AssemblyBuilder a = new AssemblyBuilder();
            int read = 0;
            Func<JObj> part = delegate { read++; return new JObj().Add("n", read); };
            Check(a.Document("C:/a/Bolt.SLDPRT", "Bolt", "Default", part) == "Bolt" && a.Document("c:/A/bolt.sldprt", "Bolt", "Default", part) == "Bolt" && read == 1, "a part is read once");
            Check(a.Document("C:/b/Bolt.SLDPRT", "Bolt", "Default", part) == "Bolt (2)" && read == 2, "another part with the same name stays apart");
            ComponentData c = new ComponentData { Name = "Bolt-1", Hidden = true, Fixed = true, Transform = turned };
            JObj placed = AssemblyBuilder.Placed(c, "Bolt", null), sub = AssemblyBuilder.Placed(c, null, new JArr(placed));
            string s = W(sub);
            Check(s.StartsWith("{\"name\":\"Bolt-1\",\"suppressed\":false,\"visible\":false,\"grounded\":true,\"matrix_mm\":[") && s.Contains("\"children\":[{") && s.Contains("\"document\":\"Bolt\""), "placed: " + s);

            a.LeaveOut(new[]
            {
                Item(1, "Front Plane", "RefPlane"), Item(2, "Origin", "OriginProfileFeature"), Item(3, "Bolt-1", "Reference"), Item(4, "Comments", "CommentsFolder"),
                Item(5, "Mates", "MateGroup", Item(6, "Concentric1", "MateConcentric")), Item(7, "Cut-Extrude1", "Cut")
            }, "Sub-1/");
            s = W(a.Build(new JArr(sub)).Get("refusals"));
            Check(s.Contains("Sub-1/Concentric1 (MateConcentric): mates") && s.Contains("Sub-1/Cut-Extrude1 (Cut): features of an assembly") && s.Split('\n').Length == 1 && !s.Contains("Plane") && !s.Contains("Comments"), "what an assembly leaves out: " + s);
        }

        private static TreeItem BaseFlange(Action<BaseFlangeData> change)
        {
            TreeItem item = Extrude(1, "Base-Flange1", "SMBaseFlange", null);
            BaseFlangeData b = new BaseFlangeData { Thickness = 0.002, BendRadius = 0.001, KFactor = 0.44, UsesKFactor = true, Reversed = true };
            if (change != null) change(b);
            item.Data = b;
            return item;
        }

        /// <summary>A flange on the edge from (0, 0) to (40, 0) mm, on the front of the 2 mm sheet, drawn as an upright rectangle.</summary>
        private static TreeItem EdgeFlange(double drawnHeight, Action<EdgeFlangeData> change)
        {
            TreeItem sketch = Item(95, "Sketch9", "ProfileFeature"), item = Item(96, "Edge-Flange1", "EdgeFlange", sketch);
            // x along the edge, y straight up, and the origin on the edge's start.
            SketchData outline = new SketchData { ModelToSketch = new double[] { 1, 0, 0, 0, 0, -1, 0, 1, 0, 0, -0.002, 0, 1 } };
            double h = drawnHeight;
            outline.Curves.AddRange(new[] { Line(0, 0, 0.04, 0), Line(0.04, 0, 0.04, h), Line(0.04, h, 0, h), Line(0, h, 0, 0) });
            sketch.Data = outline;
            EdgeFlangeData f = new EdgeFlangeData
            {
                Edges = 1, EdgeStart = new[] { 0.04, 0, 0.002 }, EdgeEnd = new[] { 0, 0, 0.002 }, Body = "Base-Flange1", BendRadius = 0.001, Length = 0.02,
                Angle = Math.PI / 2, LengthType = 1, MeasuredFrom = 1, Position = 1
            };
            if (change != null) change(f);
            item.Data = f;
            return item;
        }

        private static void SheetMetalTests()
        {
            string s = W(Last(BaseFlange(null)));
            Check(s.Contains("\"thickness_mm\":2,\"bend_radius_mm\":1,\"k_factor\":0.44,\"flip\":false,\"body_name\":\"Base-Flange1\""), "base flange: " + s);
            Check(Reason(Last(BaseFlange(delegate(BaseFlangeData b) { b.Reversed = false; }))).Contains("which side"), "a sheet on a side that was not confirmed");
            Check(Reason(Last(BaseFlange(delegate(BaseFlangeData b) { b.UsesKFactor = false; }))).Contains("K factor"), "a sheet with a bend table");
            Check(Reason(Last(Extrude(3, "Block", "Extrusion", null), BaseFlange(null))).Contains("not the first shape"), "a second base flange");

            s = W(Last(BaseFlange(null), EdgeFlange(0.018, null)));
            Check(s.Contains("\"edges\":[[20,0,2]],\"height\":20,\"angle\":90,\"radius\":1,\"position\":\"inside\",\"height_from\":\"outer\""), "edge flange: " + s);
            s = Reason(Last(BaseFlange(null), EdgeFlange(0.015, null)));
            Check(s.Contains("plain rectangle"), "an outline that was edited: " + s);
            Check(Reason(Last(BaseFlange(null), EdgeFlange(0.018, delegate(EdgeFlangeData f) { f.Edges = 2; }))).Contains("2 edges"), "a flange on two edges");
            Check(Reason(Last(BaseFlange(null), EdgeFlange(0.018, delegate(EdgeFlangeData f) { f.Position = 2; }))).Contains("inside the outline"), "a flange in another position");
            Check(Reason(Last(BaseFlange(null), EdgeFlange(0.018, delegate(EdgeFlangeData f) { f.Angle = 1; }))).Contains("90 degrees"), "a slanted flange");
            Check(Reason(Last(BaseFlange(null), EdgeFlange(0.018, delegate(EdgeFlangeData f) { f.EdgeStart[2] = f.EdgeEnd[2] = 0; }))).Contains("front"), "a flange on the back");
            Check(Reason(Last(BaseFlange(null), Item(97, "Hem1", "Hem"))).Contains("hems"), "a hem");
        }

        private static string Reason(JObj item) { return (string)item.Get("kind") == "unsupported" ? (string)item.Get("reason") : "not left out: " + W(item); }

        private static void RolledBackTests()
        {
            TreeItem after = Item(2, "Cut1", "Cut");
            after.RolledBack = true;
            ExportContext ctx = new ExportContext();
            JArr timeline = Timeline.Build(new List<TreeItem> { Item(1, "Boss1", "Extrusion"), after }, "Default", ctx);
            JObj item = (JObj)timeline[1];
            Check((bool)item.Get("suppressed") && ((string)item.Get("reason")).Contains("rollback bar"), "a rolled back feature is listed but not part of the shape");
            Check(ctx.Warnings.Count == 1 && ctx.Warnings[0].Contains("rolled back"), "a rolled back part says so once");
        }

        private static void RootTests()
        {
            JObj units = new JObj().Add("length", "swINCHES").Add("angle", "swDEGREES");
            string r = W(ModelBuilder.Root("35.0.0", "Part1", "Default", units, new JArr(), new JArr(), new JArr(), new[] { "one" }));
            Check(r == "{\"schema\":\"dutchman-export.model/1\",\"source\":{\"app\":\"solidworks\",\"app_version\":\"35.0.0\",\"document\":\"Part1\",\"configuration\":\"Default\","
                + "\"document_units\":{\"length\":\"swINCHES\",\"angle\":\"swDEGREES\"}},\"units\":\"mm\",\"parameters\":[],\"timeline\":[],\"bodies\":[],\"warnings\":[\"one\"]}", "root: " + r);
        }

        private static void Refused(Func<object> make, string reason)
        {
            try { make(); Check(false, "refused: " + reason); }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains(reason), "refused with '" + reason + "', got '" + ex.Message + "'"); }
        }

        /// <summary>The 13 numbers of a transform to a sketch with these axes and this origin, in meters.</summary>
        private static double[] ToSketch(double[] o, double[] x, double[] y)
        {
            double[] z = Geo.Cross(x, y);
            return new[] { x[0], y[0], z[0], x[1], y[1], z[1], x[2], y[2], z[2], -Geo.Dot(o, x), -Geo.Dot(o, y), -Geo.Dot(o, z), 1 };
        }

        private static void FrameTests()
        {
            string p = W(SketchFrame.FromModelToSketch(ToSketch(new[] { 0, 0, 0.005 }, new[] { 1.0, 0, 0 }, new[] { 0, 1.0, 0 })).Plane());
            Check(p == "{\"origin\":[0,0,5],\"x_dir\":[1,0,0],\"y_dir\":[0,1,0],\"standard\":\"XY\",\"offset_mm\":5}", "front plane, moved: " + p);
            p = W(SketchFrame.FromModelToSketch(ToSketch(new[] { 0, 0.002, 0 }, new[] { 1.0, 0, 0 }, new[] { 0, 0, -1.0 })).Plane());
            Check(p.Contains("\"standard\":\"XZ\",\"offset_mm\":2"), "top plane: " + p);
            p = W(SketchFrame.FromModelToSketch(ToSketch(new[] { 0.001, 0, 0.005 }, new[] { 1.0, 0, 0 }, new[] { 0, 1.0, 0 })).Plane());
            Check(!p.Contains("standard") && p.Contains("\"origin\":[1,0,5]"), "an origin off the normal is not a standard plane: " + p);
            double c = Math.Cos(0.3), s = Math.Sin(0.3);
            SketchFrame tilted = SketchFrame.FromModelToSketch(ToSketch(new[] { 0.01, 0.02, 0.03 }, new[] { c, s, 0 }, new[] { 0, 0, 1.0 }));
            Check(Geo.Close(tilted.OriginMm, new double[] { 10, 20, 30 }, 1e-9) && Geo.Close(tilted.X, new[] { c, s, 0 }, 1e-12), "a turned and moved sketch");
            double[] scaled = ToSketch(new double[3], new[] { 1.0, 0, 0 }, new[] { 0, 1.0, 0 });
            scaled[12] = 2;
            Refused(delegate { return SketchFrame.FromModelToSketch(scaled); }, "scale");
            double[] mirrored = { 1, 0, 0, 0, 1, 0, 0, 0, -1, 0, 0, 0, 1 };
            Refused(delegate { return SketchFrame.FromModelToSketch(mirrored); }, "plain rotation");
            Refused(delegate { return SketchFrame.FromModelToSketch(new double[9]); }, "incomplete");
        }

        private static SketchBuilder Sketch() { return new SketchBuilder("t1", "Sketch1", SketchFrame.FromModelToSketch(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1 })); }

        private static void Rectangle(SketchBuilder s, double x1, double y1, double x2, double y2)
        {
            s.AddLine(x1, y1, x2, y1, false);
            s.AddLine(x2, y2, x2, y1, false); // drawn the other way round
            s.AddLine(x2, y2, x1, y2, false);
            s.AddLine(x1, y2, x1, y1, false);
        }

        private static void SketchTests()
        {
            SketchBuilder s = Sketch();
            s.AddArc(0, 0, 0.01, 0, 0, 0.01, false, false);
            s.AddArc(0, 0, 0.01, 0, 0, 0.01, true, true);
            s.AddCircle(0.05, 0, 0.002, false);
            s.AddPoint(0.05, 0);
            s.AddPoint(0.07, 0);
            string j = W(s.Build());
            Check(j.Contains("{\"id\":\"a1\",\"center\":[0,0],\"start\":[10,0],\"end\":[0,10],\"radius_mm\":10,\"sweep_deg\":90,\"construction\":false}"), "arc: " + j);
            Check(j.Contains("{\"id\":\"a2\",\"center\":[0,0],\"start\":[0,10],\"end\":[10,0],\"radius_mm\":10,\"sweep_deg\":270,\"construction\":true}"), "a clockwise arc is turned round: " + j);
            Check(j.Contains("\"points\":[{\"id\":\"p1\",\"position\":[70,0]}]"), "a circle's center is not a point of its own: " + j);
            Refused(delegate { return Sketch().AddArc(0, 0, 0.01, 0, 0, 0.02, false, false); }, "equally far");
        }

        private static void RegionTests()
        {
            SketchBuilder s = Sketch();
            Rectangle(s, 0, 0, 0.04, 0.03);
            s.AddCircle(0.01, 0.01, 0.005, false);
            s.AddCircle(0.01, 0.01, 0.002, false);
            s.AddCircle(0.06, 0.01, 0.002, false);
            s.AddLine(0, 0, 0.04, 0.03, true);
            string j = W(s.DefaultProfiles());
            Check(j == "[{\"loops\":[{\"outer\":true,\"curves\":[\"l1\",\"l2\",\"l3\",\"l4\"]},{\"outer\":false,\"curves\":[\"c1\"]}]},"
                + "{\"loops\":[{\"outer\":true,\"curves\":[\"c2\"]}]},{\"loops\":[{\"outer\":true,\"curves\":[\"c3\"]}]}]", "a hole, an island in it, and a separate circle: " + j);

            SketchBuilder slot = Sketch();
            slot.AddLine(0, 0, 0.02, 0, false);
            slot.AddArc(0.02, 0.005, 0.02, 0, 0.02, 0.01, false, false);
            slot.AddLine(0.02, 0.01, 0, 0.01, false);
            slot.AddArc(0, 0.005, 0, 0, 0, 0.01, true, false);
            Check(W(slot.DefaultProfiles()).Contains("[\"l1\",\"a1\",\"l2\",\"a2\"]"), "lines and arcs join into one loop");

            SketchBuilder open = Sketch();
            open.AddLine(0, 0, 0.01, 0, false);
            Refused(delegate { return open.DefaultProfiles(); }, "open");
            SketchBuilder branch = Sketch();
            Rectangle(branch, 0, 0, 0.01, 0.01);
            branch.AddLine(0, 0, 0.01, 0.01, false);
            Refused(delegate { return branch.DefaultProfiles(); }, "branches");
            SketchBuilder touching = Sketch();
            touching.AddCircle(0, 0, 0.01, false);
            touching.AddCircle(-0.005, 0, 0.005, false);
            Refused(delegate { return touching.DefaultProfiles(); }, "touch");
            SketchBuilder crossing = Sketch();
            Rectangle(crossing, 0, 0.01, 0.04, 0.02);
            Rectangle(crossing, 0.01, 0, 0.02, 0.04);
            Refused(delegate { return crossing.DefaultProfiles(); }, "cross");
            Refused(delegate { return Sketch().DefaultProfiles(); }, "no closed contour");
        }

        private static ExtrudeSide Side(string end, double depth) { return new ExtrudeSide { EndCondition = "swEndCond" + end, Depth = depth }; }

        private static void ExtentTests()
        {
            Check(W(Extrusion.Extent(Side("Blind", 0.01), null, true)) == "{\"type\":\"distance\",\"distance_mm\":10,\"direction\":\"positive\"}", "blind");
            Check(W(Extrusion.Extent(Side("Blind", 0.01), null, false)).Contains("\"negative\""), "blind, reversed");
            Check(W(Extrusion.Extent(Side("MidPlane", 0.01), null, false)) == "{\"type\":\"distance\",\"distance_mm\":10,\"direction\":\"symmetric\"}", "mid-plane keeps the whole thickness");
            Check(W(Extrusion.Extent(Side("ThroughAll", 0), null, false)) == "{\"type\":\"through_all\",\"direction\":\"negative\"}", "through all");
            Check(W(Extrusion.Extent(Side("ThroughAll", 0), Side("ThroughAll", 0), true)).Contains("\"symmetric\""), "through all, both ways");
            string two = "{\"type\":\"two_sides\",\"distance_mm\":10,\"distance2_mm\":4}";
            Check(W(Extrusion.Extent(Side("Blind", 0.01), Side("Blind", 0.004), true)) == two, "two depths");
            Check(W(Extrusion.Extent(Side("Blind", 0.004), Side("Blind", 0.01), false)) == two, "two depths, reversed");
            Refused(delegate { return Extrusion.Extent(Side("UpToSurface", 0), null, true); }, "swEndCondUpToSurface");
            Refused(delegate { return Extrusion.Extent(Side("Blind", 0.01), Side("ThroughAll", 0), true); }, "swEndCondThroughAll");
            Refused(delegate { return Extrusion.Extent(Side("Blind", 0), null, true); }, "positive length");
        }

        private static void BodyTests()
        {
            string b = W(ModelBuilder.Body("Body1", new[] { 0.02, 0.015, 0.005, 1.2e-5, 3.8e-3, 0 }));
            Check(b == "{\"name\":\"Body1\",\"volume_mm3\":12000,\"area_mm2\":3800,\"center_of_mass_mm\":[20,15,5]}", "body in mm: " + b);
            Refused(delegate { return ModelBuilder.Body("Body1", new double[4]); }, "incomplete");
        }

        private static void DesignFileTests()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dxi-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string b = System.IO.Path.Combine(dir, "part");
                Check(DesignFiles.FreeDesignPath(b) == b + ".sc", "first design name");
                System.IO.File.WriteAllText(b + ".sc", "");
                Check(DesignFiles.FreeDesignPath(b) == b + " (2).sc", "an existing design is never replaced");
                Check(DesignFiles.FreeScriptPath(b + ".sc") == b + " (2).solidcraft.json", "the whole export takes the next free name");
                Check(DesignFiles.FreeScriptPath(b + " v1.2.SC") == b + " v1.2.solidcraft.json", "only the .sc ending is replaced");
                System.IO.File.WriteAllText(b + " (2).model.json", "");
                Check(DesignFiles.FreeScriptPath(b) == b + " (3).solidcraft.json", "an existing model file is never replaced");
                Check(DesignFiles.InstalledCli(new string[] { null, "", dir }) == null, "no installed SolidCraft");
                Check(DesignFiles.StartProblem(0) == null, "a SolidCraft that starts has no problem");
                Check(DesignFiles.StartProblem(-1073741511) == "SolidCraft did not start. It needs Windows 10 or newer.", "an older Windows is named");
                Check(DesignFiles.StartProblem(3).Contains("exit code 3"), "another start problem gives the code");
                string folder = System.IO.Path.Combine(dir, "SolidCraft");
                System.IO.Directory.CreateDirectory(folder);
                string cli = System.IO.Path.Combine(folder, "solidcraft-cli.exe");
                System.IO.File.WriteAllText(cli, "");
                Check(DesignFiles.InstalledCli(new string[] { null, dir }) == cli, "installed SolidCraft is found");
                Check(DesignFiles.InstalledClis(new string[] { dir, dir }).Count == 1, "one installed SolidCraft is listed once");
                Check(DesignFiles.ParseVersion("solidcraft-cli 0.66.0\n").Equals(new Version(0, 66, 0)), "a printed version is read");
                Check(DesignFiles.ParseVersion("") == null && DesignFiles.ParseVersion(null) == null, "no printed version");
                Check(DesignFiles.Newest(new Version[] { new Version(0, 49, 0), null, new Version(0, 66, 0), new Version(0, 9, 0) }) == 2, "the newest SolidCraft is used");
                Check(DesignFiles.Newest(new Version[] { null }) == -1, "no known version");
                Check(DesignFiles.VersionProblem(new Version(0, 49, 0)) == "SolidCraft 0.49.0 is too old for this exporter. Install SolidCraft 0.61 or newer and export again.", "an old SolidCraft is named");
                Check(DesignFiles.VersionProblem(new Version(0, 61, 0)) == null && DesignFiles.VersionProblem(null) == null, "a new enough SolidCraft has no problem");
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }
    }
}
