using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Dutchman.Export.Sw
{
    /// <summary>
    /// Copies what defines a feature out of SolidWorks' objects into plain values. It never calls ModifyDefinition.
    /// </summary>
    public sealed class FeatureReader
    {
        private readonly IModelDoc2 _doc;

        public FeatureReader(IModelDoc2 doc) { _doc = doc; }

        /// <summary>The feature's data, or null when this version does not read its type.</summary>
        public object Read(IFeature f, string type)
        {
            switch (type)
            {
                case "ProfileFeature":
                case "3DProfileFeature": return Sketch((ISketch)f.GetSpecificFeature2());
                case "Extrusion":
                case "Boss":
                case "Cut": return Extrude(f.GetDefinition() as IExtrudeFeatureData2);
                case "Revolution":
                case "RevCut": return Revolve(f.GetDefinition() as IRevolveFeatureData2);
                case "Fillet": return Fillet(f.GetDefinition() as ISimpleFilletFeatureData2);
                case "Chamfer": return Chamfer(f.GetDefinition() as IChamferFeatureData2);
                case "HoleWzd": return Hole(f.GetDefinition() as IWizardHoleFeatureData2);
                case "Shell": return Shell(f.GetDefinition() as IShellFeatureData);
                case "Sweep":
                case "SweepCut": return Sweep(f.GetDefinition() as ISweepFeatureData);
                case "Blend":
                case "BlendCut": return Loft(f.GetDefinition() as ILoftFeatureData);
                case "SMBaseFlange": return BaseFlange(f.GetDefinition() as IBaseFlangeFeatureData);
                case "EdgeFlange": return EdgeFlange(f.GetDefinition() as IEdgeFlangeFeatureData);
                case "BreakCorner": return BreakCorner(f.GetDefinition() as IBreakCornerFeatureData);
                case "LPattern": return LinearPattern(f.GetDefinition() as ILinearPatternFeatureData);
                case "CirPattern": return CircularPattern(f.GetDefinition() as ICircularPatternFeatureData);
                default: return null;
            }
        }

        // ---- sketches ----

        private static SketchData Sketch(ISketch sketch)
        {
            SketchData data = new SketchData { Is3D = sketch.Is3D() };
            if (data.Is3D) return data;
            data.ModelToSketch = Numbers(sketch.ModelToSketchTransform.ArrayData);
            foreach (ISketchSegment segment in Items(sketch.GetSketchSegments())) data.Curves.Add(Curve(segment));
            foreach (ISketchPoint point in Items(sketch.GetSketchPoints2())) data.Points.Add(At(point));
            return data;
        }

        private static SketchCurve Curve(ISketchSegment segment)
        {
            SketchCurve c = new SketchCurve { Kind = ((swSketchSegments_e)segment.GetType()).ToString(), Construction = segment.ConstructionGeometry };
            ISketchLine line = segment as ISketchLine;
            ISketchArc arc = segment as ISketchArc;
            if (line != null)
            {
                c.Infinite = line.Infinite;
                c.Start = At((ISketchPoint)line.GetStartPoint2());
                c.End = At((ISketchPoint)line.GetEndPoint2());
            }
            else if (arc != null)
            {
                c.Start = At((ISketchPoint)arc.GetStartPoint2());
                c.End = At((ISketchPoint)arc.GetEndPoint2());
                c.Center = At((ISketchPoint)arc.GetCenterPoint2());
                c.Radius = arc.GetRadius();
                c.Circle = arc.IsCircle() == 1;
                c.Turn = arc.GetRotationDir();
            }
            return c;
        }

        private static double[] At(ISketchPoint p) { return new[] { p.X, p.Y }; }

        // ---- extrudes ----

        private ExtrudeData Extrude(IExtrudeFeatureData2 d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            object direction1, direction2;
            int type1, type2;
            ExtrudeData e = new ExtrudeData
            {
                IsBase = d.IsBaseExtrude(), IsBoss = d.IsBossFeature(), Reversed = d.ReverseDirection, FlipSideToCut = d.FlipSideToCut,
                Thin = d.IsThinFeature(), Merge = d.Merge, Start = ((swStartConditions_e)d.FromType).ToString(),
                Scoped = d.FeatureScope, AutoScope = d.AutoSelect, First = Side(d, true), Second = d.BothDirections ? Side(d, false) : null
            };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                e.PickedContours = d.GetContoursCount();
                d.GetDirectionReference(out direction1, out type1, out direction2, out type2);
                e.PickedDirection = type1 != -1;
                foreach (IBody2 body in Items(d.FeatureScopeBodies)) e.ScopeBodies.Add(body.Name);
            });
            return e;
        }

        private static ExtrudeSide Side(IExtrudeFeatureData2 d, bool forward)
        {
            return new ExtrudeSide
            {
                EndCondition = ((swEndConditions_e)d.GetEndCondition(forward)).ToString(), Depth = d.GetDepth(forward),
                Draft = d.GetDraftWhileExtruding(forward), DraftOutward = d.GetDraftOutward(forward), DraftAngle = d.GetDraftAngle(forward)
            };
        }

        // ---- revolves ----

        private RevolveData Revolve(IRevolveFeatureData2 d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            RevolveData r = new RevolveData
            {
                IsBoss = d.IsBossFeature(), Thin = d.IsThinFeature(), Merge = d.Merge, Scoped = d.FeatureScope, AutoScope = d.AutoSelect,
                FirstAngle = d.GetRevolutionAngle(true), SecondAngle = d.GetRevolutionAngle(false)
            };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                r.PickedContours = d.GetContoursCount();
                foreach (IBody2 body in Items(d.FeatureScopeBodies)) r.ScopeBodies.Add(body.Name);
                double[] axis = Line(d.Axis);
                r.AxisStart = axis.Take(3).ToArray();
                r.AxisEnd = axis.Skip(3).ToArray();
            });
            return r;
        }

        /// <summary>Two points, in the part's coordinates, of a line that was picked: a sketch line, a reference axis, or a straight edge.</summary>
        private static double[] Line(object picked)
        {
            ISketchLine line = picked as ISketchLine;
            if (line != null)
            {
                IMathTransform toPart = ToPart(((ISketchSegment)picked).GetSketch());
                return InPart((ISketchPoint)line.GetStartPoint2(), toPart).Concat(InPart((ISketchPoint)line.GetEndPoint2(), toPart)).ToArray();
            }
            IFeature feature = picked as IFeature;
            IRefAxis axis = (feature == null ? picked : feature.GetSpecificFeature2()) as IRefAxis;
            if (axis != null) return Numbers(axis.GetRefAxisParams()).Take(6).ToArray();
            IEdge edge = picked as IEdge;
            if (edge != null && ((ICurve)edge.GetCurve()).IsLine()) return Ends(edge);
            throw new InvalidOperationException("its axis is not a sketch line, a reference axis, or a straight edge");
        }

        private static IMathTransform ToPart(ISketch sketch) { return (IMathTransform)sketch.ModelToSketchTransform.Inverse(); }

        private static double[] InPart(ISketchPoint p, IMathTransform toPart)
        {
            // As in the model, a point is multiplied as a row and then moved.
            double[] t = Numbers(toPart.ArrayData), at = { p.X, p.Y, p.Z };
            return Enumerable.Range(0, 3).Select(i => at[0] * t[i] + at[1] * t[3 + i] + at[2] * t[6 + i] + t[9 + i]).ToArray();
        }

        // ---- sweeps ----

        private SectionFeatureData Sweep(ISweepFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            SectionFeatureData s = new SectionFeatureData
            {
                IsBoss = d.IsBossFeature(), Thin = d.IsThinFeature(), Merge = d.Merge, Scoped = d.FeatureScope, AutoScope = d.AutoSelect
            };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                if (d.CircularProfile) s.Odd = "it has a round profile without a sketch, which is not translated yet";
                else if (d.GetGuideCurvesCount() > 0) s.Odd = "it has guide curves, which are not translated";
                else if (d.TwistControlType != 0 || d.GetTwistAngle() != 0 || d.PathAlignmentType != 0) s.Odd = "its profile does not just follow the path, which is not translated yet";
                else if (d.StartTangencyType != 0 || d.EndTangencyType != 0 || d.AlignWithEndFaces) s.Odd = "its ends are shaped in a special way, which is not translated";
                if (s.Odd != null) return;
                IFeature profile = d.Profile as IFeature, path = d.Path as IFeature;
                if (profile == null || path == null) { s.Odd = "its profile and its path are not both sketches, which is not translated yet"; return; }
                s.Sections.Add(profile.GetID());
                s.Path = path.GetID();
                foreach (IBody2 body in Items(d.FeatureScopeBodies)) s.ScopeBodies.Add(body.Name);
            });
            return s;
        }

        // ---- lofts ----

        private SectionFeatureData Loft(ILoftFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            SectionFeatureData l = new SectionFeatureData
            {
                IsBoss = d.IsBossFeature(), Thin = d.IsThinFeature(), Merge = d.Merge, Scoped = d.FeatureScope, AutoScope = d.AutoSelect
            };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                if (d.GetGuideCurvesCount() > 0 || d.Centerline != null) l.Odd = "it has guide curves or a center line, which are not translated";
                else if (d.Close) l.Odd = "it closes on itself, which is not translated";
                else if (d.StartTangencyType != 0 || d.EndTangencyType != 0) l.Odd = "its ends are shaped in a special way, which is not translated";
                if (l.Odd != null) return;
                foreach (object section in Items(d.Profiles))
                {
                    IFeature sketch = section as IFeature;
                    if (sketch == null) { l.Odd = "not all of its sections are sketches, which is not translated yet"; return; }
                    l.Sections.Add(sketch.GetID());
                }
                if (l.Sections.Count != d.GetProfileCount()) l.Odd = "not every section could be read";
                foreach (IBody2 body in Items(d.FeatureScopeBodies)) l.ScopeBodies.Add(body.Name);
            });
            return l;
        }

        // ---- shells ----

        private ShellData Shell(IShellFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            ShellData s = new ShellData { Thickness = d.Thickness, Direction = d.Direction };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                s.OtherThicknesses = d.GetMultipleThicknessFacesCount();
                foreach (IFace2 face in Items(d.FacesRemoved))
                {
                    string body = ((IBody2)face.GetBody()).Name;
                    if (s.Body != null && s.Body != body) throw new InvalidOperationException("it changes several bodies at once");
                    s.Body = body;
                    // The middle of one of the triangles that SolidWorks draws the face with, moved onto the face itself.
                    double[] t = Numbers(face.GetTessTriangles(true));
                    if (t.Length < 9) throw new InvalidOperationException("the place of an open face could not be read");
                    double[] on = Numbers(face.GetClosestPointOn((t[0] + t[3] + t[6]) / 3, (t[1] + t[4] + t[7]) / 3, (t[2] + t[5] + t[8]) / 3));
                    s.Faces.Add(on.Take(3).ToArray());
                }
                if (s.Faces.Count != d.FacesRemovedCount) throw new InvalidOperationException("not every open face could be read");
            });
            return s;
        }

        // ---- holes ----

        private HoleData Hole(IWizardHoleFeatureData2 d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            HoleData h = new HoleData
            {
                EndCondition = ((swEndConditions_e)d.EndCondition).ToString(), Thread = d.CosmeticThreadType > 0,
                Scoped = d.FeatureScope, AutoScope = d.AutoSelect
            };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                // Not every point of the position sketch is a hole, so the feature is asked which ones are.
                foreach (ISketchPoint p in Items(d.GetSketchPoints())) h.Positions.Add(InPart(p, ToPart(p.GetSketch())));
                if (h.Positions.Count != d.GetSketchPointCount()) throw new InvalidOperationException("not every position could be read");
                foreach (IBody2 body in Items(d.FeatureScopeBodies)) h.ScopeBodies.Add(body.Name);
            });
            return h;
        }

        // ---- sheet metal ----

        private BaseFlangeData BaseFlange(IBaseFlangeFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            CustomBendAllowance allowance = (CustomBendAllowance)d.GetCustomBendAllowance();
            return new BaseFlangeData
            {
                Thickness = d.Thickness, BendRadius = d.BendRadius, KFactor = d.KFactor, Reversed = d.ReverseDirection,
                UsesKFactor = allowance != null && allowance.Type == (int)swBendAllowanceTypes_e.swBendAllowanceKFactor
            };
        }

        private EdgeFlangeData EdgeFlange(IEdgeFlangeFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            EdgeFlangeData f = new EdgeFlangeData
            {
                BendRadius = d.BendRadius, Length = d.OffsetDistance, Angle = d.BendAngle, LengthType = d.OffsetType, MeasuredFrom = d.OffsetDimType,
                Position = d.PositionType, PositionOffset = d.UsePositionOffset
            };
            if (d.UsePositionTrimSideBends) f.Odd = "it trims the bends beside it, which is not translated";
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                f.Edges = d.GetEdgeCount();
                if (d.OffsetReference != null || d.AngleReference != null) f.Odd = "it goes up to something else in the part, which is not translated";
                if (f.Edges != 1) return;
                IEdge edge = (IEdge)Items(d.Edges).First();
                f.Body = ((IBody2)edge.GetBody()).Name;
                f.EdgeStart = Along(edge, 0);
                f.EdgeEnd = Along(edge, 1);
            });
            return f;
        }

        /// <summary>A rounded corner of a sheet is a fillet on the short edge there.</summary>
        private EdgeFeatureData BreakCorner(IBreakCornerFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            EdgeFeatureData f = new EdgeFeatureData();
            // 0 rounds the corner. That was confirmed on a real part.
            if (d.BreakType != 0) f.Odd = "it does not round the corners, which is not translated yet";
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                object[] picked = Items(d.Entities).ToArray();
                if (picked.Length != d.GetEntitiesCount()) f.Odd = "not every corner it picks could be read";
                foreach (object entity in picked)
                {
                    IEdge edge = entity as IEdge;
                    if (edge == null) { f.Odd = "it picks whole faces instead of corners, which is not translated yet"; return; }
                    EdgePick pick = Pick(edge);
                    pick.Radius = d.Distance;
                    f.Edges.Add(pick);
                }
            });
            return f;
        }

        // ---- patterns ----

        private PatternData LinearPattern(ILinearPatternFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            PatternData p = new PatternData
            {
                First = d.D1TotalInstances, Second = d.IsDirection2Specified() ? d.D2TotalInstances : 1,
                Scoped = d.FeatureScope, AutoScope = d.AutoSelect
            };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                p.Odd = Odd(d.BodyPattern || d.GetPatternBodyCount() > 0, d.GetPatternFaceCount(), d.GetSkippedItemCount(), d.VarySketch || d.InstancesToVary, d.GeometryPattern);
                if (p.Second > 1 && d.D2PatternSeedOnly) p.Odd = "its second direction copies the original only, which is not translated yet";
                if (p.Odd == null) AddCopies(p, d.PatternFeatureArray, d.FeatureScopeBodies, d.GetTransform);
            });
            return p;
        }

        private PatternData CircularPattern(ICircularPatternFeatureData d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            PatternData p = new PatternData { First = d.TotalInstances, Scoped = d.FeatureScope, AutoScope = d.AutoSelect };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                p.Odd = Odd(d.BodyPattern || d.GetPatternBodyCount() > 0, d.GetPatternFaceCount(), d.GetSkippedItemCount(), d.VarySketch || d.InstancesToVary, d.GeometryPattern);
                if (d.Direction2) p.Odd = "it goes both ways around, which is not translated yet";
                if (p.Odd != null) return;
                double[] axis = Line(d.Axis);
                p.AxisStart = axis.Take(3).ToArray();
                p.AxisEnd = axis.Skip(3).ToArray();
                AddCopies(p, d.PatternFeatureArray, d.FeatureScopeBodies, d.GetTransform);
            });
            return p;
        }

        private static string Odd(bool bodies, int faces, int skipped, bool vary, bool geometry)
        {
            return bodies ? "it copies bodies, which is not translated yet" : faces > 0 ? "it copies faces, which is not translated yet"
                : skipped > 0 ? "it leaves out some copies, which is not translated yet" : vary ? "its copies differ from the original, which is not translated"
                : geometry ? "it copies the finished shape instead of the feature, which is not translated yet" : null;
        }

        private static void AddCopies(PatternData p, object seeds, object bodies, Func<int, MathTransform> place)
        {
            foreach (IFeature seed in Items(seeds)) p.Seeds.Add(seed.GetID());
            foreach (IBody2 body in Items(bodies)) p.ScopeBodies.Add(body.Name);
            // Number 0 is the original.
            for (int i = 0; i < p.First * p.Second; i++)
            {
                IMathTransform at = place(i);
                if (at == null) throw new InvalidOperationException("the places of its copies could not all be read");
                p.Transforms.Add(Numbers(at.ArrayData));
            }
        }

        // ---- fillets and chamfers ----

        private EdgeFeatureData Fillet(ISimpleFilletFeatureData2 d)
        {
            // Every other fillet type has its own definition.
            if (d == null) throw new InvalidOperationException("it is not a fillet with a constant radius, which is not translated yet");
            EdgeFeatureData f = new EdgeFeatureData { AlongTangents = d.PropagateToTangentFaces };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                if (d.Type != (int)swSimpleFilletType_e.swConstRadiusFillet) f.Odd = "it is not a fillet with a constant radius, which is not translated yet";
                else if (d.GetLoopCount() > 0 || d.GetFeatureCount() > 0 || d.GetHoldLineCount() > 0) f.Odd = "it picks faces or features instead of edges, which is not translated yet";
                else if (d.GetSetbackVerticesCount() > 0) f.Odd = "it has setbacks at its corners, which are not translated";
                else if (d.CurvatureContinuous || d.ConstantWidth || d.AsymmetricFillet || d.ConicTypeForCrossSectionProfile != 0 || d.EnablePartialEdgeParameters)
                    f.Odd = "its section is not a plain arc along the whole edge, which is not translated";
                object[] edges = Items(d.Edges).ToArray();
                if (edges.Length != d.GetEdgeCount()) f.Odd = "not every edge it picks could be read";
                foreach (object edge in edges)
                {
                    EdgePick pick = Pick((IEdge)edge);
                    pick.Radius = d.IsMultipleRadius ? d.GetRadius(edge) : d.DefaultRadius;
                    f.Edges.Add(pick);
                }
            });
            return f;
        }

        private EdgeFeatureData Chamfer(IChamferFeatureData2 d)
        {
            if (d == null) throw new InvalidOperationException("SolidWorks gave no definition for it");
            EdgeFeatureData c = new EdgeFeatureData { AlongTangents = d.TangentPropagation, ChamferType = ((swChamferType_e)d.Type).ToString() };
            WithSelections(d.AccessSelections(_doc, null), d.ReleaseSelectionAccess, delegate
            {
                c.Distance = d.GetEdgeChamferDistance(0);
                c.OtherDistance = d.GetEdgeChamferDistance(1);
                c.Angle = d.EdgeChamferAngle;
                if (d.GetFaceCount() > 0 || d.LoopCount > 0) c.Odd = "it picks faces or loops instead of edges, which is not translated yet";
                object[] edges = Items(d.Edges).ToArray();
                if (edges.Length != d.GetEdgeCount()) c.Odd = "not every edge it picks could be read";
                foreach (object edge in edges) c.Edges.Add(Pick((IEdge)edge));
            });
            return c;
        }

        private static EdgePick Pick(IEdge edge)
        {
            return new EdgePick { Middle = Along(edge, 0.5), Body = ((IBody2)edge.GetBody()).Name, GoesOn = GoesOn(edge) };
        }

        private static double[] Ends(IEdge edge) { return Along(edge, 0).Concat(Along(edge, 1)).ToArray(); }

        /// <summary>The point at a part of the way along an edge, from 0 at its start to 1 at its end.</summary>
        private static double[] Along(IEdge edge, double part) { return Evaluate(edge, part).Take(3).ToArray(); }

        /// <summary>
        /// The point and then the direction there. An edge's curve can count from another place than the edge does, so the
        /// way is measured from the edge's start, and the edge's end shows in which direction to go.
        /// </summary>
        private static double[] Evaluate(IEdge edge, double part)
        {
            ICurve curve = (ICurve)edge.GetCurve();
            double[] p = Numbers(edge.GetCurveParams2());
            double start = curve.ReverseEvaluate(p[0], p[1], p[2]), length = p[7] - p[6];
            foreach (double way in new[] { length, -length })
            {
                double[] end = Numbers(curve.Evaluate2(start + way, 1));
                if (!Geo.Close(end.Take(3).ToArray(), p.Skip(3).Take(3).ToArray(), 1e-7)) continue;
                double[] at = Numbers(curve.Evaluate2(start + way * part, 1));
                return at.Take(6).ToArray();
            }
            throw new InvalidOperationException("the course of a picked edge could not be followed");
        }

        /// <summary>Whether another edge goes on smoothly from an end of this one.</summary>
        private static bool GoesOn(IEdge edge)
        {
            foreach (int end in new[] { 0, 1 })
            {
                IVertex vertex = (IVertex)(end == 0 ? edge.GetStartVertex() : edge.GetEndVertex());
                // A closed edge, such as a circle, has no vertex.
                if (vertex == null) continue;
                double[] here = Evaluate(edge, end), at = Numbers(vertex.GetPoint());
                foreach (IEdge other in Items(vertex.GetEdges()))
                {
                    if (ReferenceEquals(other, edge)) continue;
                    foreach (int otherEnd in new[] { 0, 1 })
                    {
                        double[] there = Evaluate(other, otherEnd);
                        if (!Geo.Close(there.Take(3).ToArray(), at, 1e-7)) continue;
                        double[] cross = Geo.Cross(Unit(here), Unit(there));
                        if (Math.Sqrt(Geo.Dot(cross, cross)) < 1e-3) return true;
                    }
                }
            }
            return false;
        }

        private static double[] Unit(double[] evaluated)
        {
            double[] d = evaluated.Skip(3).Take(3).ToArray();
            double length = Math.Sqrt(Geo.Dot(d, d));
            return d.Select(v => v / length).ToArray();
        }

        // ---- helpers ----

        /// <summary>
        /// Reads what a feature picked. SolidWorks rolls the part back to just before the feature for that, and only
        /// ReleaseSelectionAccess brings it forward again, so that is called after an error too.
        /// </summary>
        private static void WithSelections(bool access, Action release, Action read)
        {
            if (!access) throw new InvalidOperationException("SolidWorks does not let its picked items be read");
            try { read(); }
            finally { release(); }
        }

        /// <summary>The items of an array that the API returns as a plain object. Nothing at all is an empty array.</summary>
        private static IEnumerable<object> Items(object returned)
        {
            IEnumerable list = returned as IEnumerable;
            return list == null ? new object[0] : list.Cast<object>();
        }

        private static double[] Numbers(object returned) { return Items(returned).Select(n => Convert.ToDouble(n)).ToArray(); }
    }
}
