using System.Collections.Generic;

namespace Dutchman.Export
{
    /// <summary>One curve of a sketch, in meters and in the sketch's own coordinates.</summary>
    public sealed class SketchCurve
    {
        /// <summary>SolidWorks' own name for the kind, such as swSketchLINE.</summary>
        public string Kind;
        public bool Construction;
        public bool Infinite;
        public double[] Start;
        public double[] End;
        public double[] Center;
        public double Radius;
        /// <summary>The arc is a whole circle.</summary>
        public bool Circle;
        /// <summary>1 when the arc runs counter-clockwise from its start to its end, -1 when clockwise.</summary>
        public int Turn;
    }

    /// <summary>What SolidWorks says about a sketch, as plain values.</summary>
    public sealed class SketchData
    {
        public bool Is3D;
        /// <summary>The numbers of ISketch.ModelToSketchTransform.</summary>
        public double[] ModelToSketch;
        public readonly List<SketchCurve> Curves = new List<SketchCurve>();
        public readonly List<double[]> Points = new List<double[]>();
    }

    /// <summary>One direction of a SolidWorks extrude, as plain values.</summary>
    public sealed class ExtrudeSide
    {
        /// <summary>SolidWorks' own name for the end condition, such as swEndCondBlind.</summary>
        public string EndCondition;
        /// <summary>In meters. For a mid-plane extrude it is the whole thickness.</summary>
        public double Depth;
        public bool Draft;
        public bool DraftOutward;
        /// <summary>In radians, never negative.</summary>
        public double DraftAngle;
    }

    /// <summary>What extrudes, revolves, sweeps, and lofts have in common: how they meet the bodies that are there.</summary>
    public abstract class ProfileFeatureData
    {
        public bool IsBoss;
        public bool Thin;
        public bool Merge;
        /// <summary>How many contours were picked. 0 means the whole sketch.</summary>
        public int PickedContours;
        /// <summary>The feature is limited to some bodies.</summary>
        public bool Scoped;
        /// <summary>SolidWorks picks those bodies itself.</summary>
        public bool AutoScope;
        /// <summary>The names of the picked bodies, as they were just before the feature.</summary>
        public readonly List<string> ScopeBodies = new List<string>();
    }

    /// <summary>What SolidWorks says about an extruded boss or cut, as plain values.</summary>
    public sealed class ExtrudeData : ProfileFeatureData
    {
        public bool IsBase;
        public ExtrudeSide First;
        /// <summary>The second direction, or null when the feature has one.</summary>
        public ExtrudeSide Second;
        public bool Reversed;
        public bool FlipSideToCut;
        /// <summary>SolidWorks' own name for where the extrude starts, such as swStartSketchPlane.</summary>
        public string Start;
        /// <summary>The extrude follows a picked direction instead of the sketch's normal.</summary>
        public bool PickedDirection;
    }

    /// <summary>What SolidWorks says about a revolved boss or cut, as plain values.</summary>
    public sealed class RevolveData : ProfileFeatureData
    {
        /// <summary>In radians.</summary>
        public double FirstAngle;
        public double SecondAngle;
        /// <summary>Two points on the axis, in meters and in the part's coordinates.</summary>
        public double[] AxisStart;
        public double[] AxisEnd;
    }

    /// <summary>One picked edge.</summary>
    public sealed class EdgePick
    {
        /// <summary>The point halfway along the edge, in meters and in the part's coordinates.</summary>
        public double[] Middle;
        /// <summary>The body the edge is on, as it is named just before the feature.</summary>
        public string Body;
        /// <summary>For a fillet, in meters.</summary>
        public double Radius;
        /// <summary>The edge goes on smoothly into another edge.</summary>
        public bool GoesOn;
    }

    /// <summary>What SolidWorks says about a fillet or chamfer, as plain values.</summary>
    public sealed class EdgeFeatureData
    {
        /// <summary>What the feature has that this exporter cannot translate, or null.</summary>
        public string Odd;
        public readonly List<EdgePick> Edges = new List<EdgePick>();
        /// <summary>The feature also takes the edges that go on smoothly from the picked ones.</summary>
        public bool AlongTangents;
        /// <summary>For a chamfer: SolidWorks' own name for its type, such as swChamferAngleDistance.</summary>
        public string ChamferType;
        /// <summary>For a chamfer, in meters.</summary>
        public double Distance;
        public double OtherDistance;
        /// <summary>For a chamfer, in radians.</summary>
        public double Angle;
    }

    /// <summary>What SolidWorks says about a Hole Wizard feature, as plain values.</summary>
    public sealed class HoleData
    {
        /// <summary>SolidWorks' own name for the end condition, such as swEndCondThroughAll.</summary>
        public string EndCondition;
        /// <summary>Where each hole starts, in meters and in the part's coordinates.</summary>
        public readonly List<double[]> Positions = new List<double[]>();
        public bool Thread;
        public bool Scoped;
        public bool AutoScope;
        public readonly List<string> ScopeBodies = new List<string>();
    }

    /// <summary>What SolidWorks says about a linear or circular pattern, as plain values.</summary>
    public sealed class PatternData
    {
        /// <summary>Why this pattern cannot be translated, when the reader already sees that.</summary>
        public string Odd;
        /// <summary>The ids of the features that are copied.</summary>
        public readonly List<int?> Seeds = new List<int?>();
        /// <summary>How many there are in each direction, the original included. Second is 1 without a second direction.</summary>
        public int First = 1, Second = 1;
        /// <summary>Where every copy goes, the original included, as the 16 numbers of a MathTransform.</summary>
        public readonly List<double[]> Transforms = new List<double[]>();
        /// <summary>Two points on a circular pattern's axis, in meters and in the part's coordinates.</summary>
        public double[] AxisStart, AxisEnd;
        public bool Scoped;
        public bool AutoScope;
        public readonly List<string> ScopeBodies = new List<string>();
    }

    /// <summary>What SolidWorks says about a sweep or a loft, as plain values.</summary>
    public sealed class SectionFeatureData : ProfileFeatureData
    {
        /// <summary>Why this feature cannot be translated, when the reader already sees that.</summary>
        public string Odd;
        /// <summary>The ids of the sketches of its sections, in order. A sweep has one.</summary>
        public readonly List<int?> Sections = new List<int?>();
        /// <summary>The id of the sketch that a sweep follows.</summary>
        public int? Path;
    }

    /// <summary>What SolidWorks says about a shell, as plain values.</summary>
    public sealed class ShellData
    {
        /// <summary>In meters.</summary>
        public double Thickness;
        /// <summary>IShellFeatureData.Direction, as it is.</summary>
        public int Direction;
        /// <summary>How many faces have a thickness of their own.</summary>
        public int OtherThicknesses;
        /// <summary>One point on each face that is taken away, in meters.</summary>
        public readonly List<double[]> Faces = new List<double[]>();
        /// <summary>The name of the body, as it was just before the shell.</summary>
        public string Body;
    }

    /// <summary>What SolidWorks says about the first flange of a sheet metal part, as plain values.</summary>
    public sealed class BaseFlangeData
    {
        /// <summary>In meters.</summary>
        public double Thickness, BendRadius;
        public double KFactor;
        /// <summary>The bends unfold by the K factor, and not by a table or a fixed length.</summary>
        public bool UsesKFactor;
        public bool Reversed;
    }

    /// <summary>What SolidWorks says about an edge flange, as plain values.</summary>
    public sealed class EdgeFlangeData
    {
        /// <summary>Why this flange cannot be translated, when the reader already sees that.</summary>
        public string Odd;
        public int Edges;
        /// <summary>The ends of the picked edge, in meters.</summary>
        public double[] EdgeStart, EdgeEnd;
        public string Body;
        /// <summary>In meters.</summary>
        public double BendRadius, Length;
        /// <summary>In radians.</summary>
        public double Angle;
        /// <summary>IEdgeFlangeFeatureData's OffsetType, OffsetDimType, and PositionType, as they are.</summary>
        public int LengthType, MeasuredFrom, Position;
        public bool PositionOffset;
    }
}
