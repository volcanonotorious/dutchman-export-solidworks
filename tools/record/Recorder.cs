using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Dutchman.Export.Sw;

namespace Dutchman.Export.Record
{
    /// <summary>SolidWorks went away. The message names the last thing it was asked.</summary>
    public sealed class SolidWorksGoneException : Exception
    {
        public SolidWorksGoneException(string lastAsked) : base("SolidWorks went away; last asked: " + lastAsked) { }
    }

    /// <summary>
    /// Writes down what SolidWorks answers about a document, so that a reader can be written and tested on a computer
    /// without SolidWorks. It finds the API's members at run time, so it compiles anywhere. It only asks: it calls no
    /// member that changes, saves, or selects, and lets go of a feature's selections after reading them.
    /// </summary>
    public sealed class Recorder
    {
        private const int MostItems = 5000;
        private readonly Dictionary<string, Type> _types = new Dictionary<string, Type>();
        private readonly Dictionary<string, Type> _enums = new Dictionary<string, Type>();
        private readonly List<Type> _featureData;
        private readonly object _app;
        private object _doc;
        private string _asked = "nothing";

        public Recorder(Assembly api, Assembly constants, object app)
        {
            foreach (Type t in api.GetExportedTypes()) if (t.IsInterface) _types[t.Name] = t;
            foreach (Type t in constants.GetExportedTypes()) if (t.IsEnum) _enums[t.Name] = t;
            _featureData = Newest(_types.Values.Where(t => Regex.IsMatch(t.Name, @"^I[A-Z]\w*FeatureData\d*$")));
            _app = app;
        }

        /// <summary>Of IThing, IThing2, and IThing3, only the last.</summary>
        private static List<Type> Newest(IEnumerable<Type> types)
        {
            return types.GroupBy(t => Regex.Replace(t.Name, @"\d+$", ""))
                .Select(g => g.OrderBy(t => { string n = Regex.Match(t.Name, @"\d+$").Value; return n == "" ? 1 : int.Parse(n); }).Last()).ToList();
        }

        // ---- calling the API ----

        private Type Face(string name)
        {
            Type t;
            if (!_types.TryGetValue(name, out t)) throw new MissingMemberException("the API has no " + name);
            return t;
        }

        private int Const(string type, string name) { return Convert.ToInt32(Enum.Parse(_enums[type], name)); }

        private string EnumName(string type, object value)
        {
            Type t;
            return _enums.TryGetValue(type, out t) ? Enum.GetName(t, Convert.ToInt32(value)) ?? value.ToString() : value.ToString();
        }

        public object Get(object target, string face, string member, params object[] args)
        {
            Type t = Face(face);
            MethodInfo m = t.GetMethod(member) ?? t.GetMethod("get_" + member);
            if (m == null) throw new MissingMemberException(face + " has no " + member);
            _asked = face + "." + member;
            try { return m.Invoke(target, args); }
            catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
        }

        /// <summary>The answer, ready to write, or the error it gave.</summary>
        private object Ask(object target, string face, string member, params object[] args)
        {
            try { return Value(Get(target, face, member, args), 0); }
            catch (Exception ex) { return Error(ex); }
        }

        /// <summary>The error, ready to write. A lost connection is not written down: it ends the recording.</summary>
        private JObj Error(Exception ex)
        {
            if (ex is SolidWorksGoneException) throw ex;
            if (BusyFilter.IsGone(ex)) throw new SolidWorksGoneException(_asked);
            return new JObj().Add("error", Clean(ex.GetType().Name + ": " + ex.Message));
        }

        // ---- writing values ----

        /// <summary>No folder and no user name: only the last part of a path stays.</summary>
        public static string Clean(string s)
        {
            if (s == null) return null;
            s = Regex.Replace(s, @"(?:[A-Za-z]:)?\\+(?:[^\\/:*?""<>|\r\n]+\\)*", "");
            string user = Environment.UserName;
            return string.IsNullOrEmpty(user) ? s : Regex.Replace(s, @"\b" + Regex.Escape(user) + @"\b", "<user>", RegexOptions.IgnoreCase);
        }

        private object Value(object v, int depth)
        {
            if (v == null || v is bool || v is int || v is short || v is long || v is byte) return v;
            if (v is string) return Clean((string)v);
            if (v is float) v = (double)(float)v;
            if (v is double)
            {
                double d = (double)v;
                return double.IsNaN(d) || double.IsInfinity(d) ? (object)d.ToString() : d;
            }
            if (v is DBNull) return null;
            if (v is Enum || v is uint || v is ushort || v is sbyte || v is ulong) return v.ToString();
            if (v is Array)
            {
                JArr list = new JArr();
                foreach (object x in (Array)v)
                {
                    if (list.Count == MostItems) { list.Add("... " + ((Array)v).Length + " in all"); break; }
                    list.Add(Value(x, depth));
                }
                return list;
            }
            return Describe(v, depth);
        }

        private bool Is(object v, string face)
        {
            Type t;
            return _types.TryGetValue(face, out t) && t.IsInstanceOfType(v);
        }

        /// <summary>An API object, in few words: enough to find it again and to know its shape.</summary>
        private object Describe(object v, int depth)
        {
            JObj o = new JObj();
            if (Is(v, "IFeature"))
                return o.Add("feature", Ask(v, "IFeature", "Name")).Add("id", Ask(v, "IFeature", "GetID")).Add("type", Ask(v, "IFeature", "GetTypeName2"));
            if (Is(v, "IEdge")) return Edge(v);
            if (Is(v, "IFace2")) return FaceOf(v);
            if (Is(v, "IVertex")) return o.Add("vertex", Ask(v, "IVertex", "GetPoint"));
            if (Is(v, "ISketchPoint"))
                return o.Add("sketch_point", Ask(v, "ISketchPoint", "GetID")).Add("at", new JArr(Ask(v, "ISketchPoint", "X"), Ask(v, "ISketchPoint", "Y"), Ask(v, "ISketchPoint", "Z")));
            if (Is(v, "ISketchSegment")) return o.Add("sketch_segment", Ask(v, "ISketchSegment", "GetID")).Add("type", Ask(v, "ISketchSegment", "GetType"));
            if (Is(v, "IMathTransform")) return o.Add("transform", Ask(v, "IMathTransform", "ArrayData"));
            if (Is(v, "IMathVector")) return o.Add("vector", Ask(v, "IMathVector", "ArrayData"));
            if (Is(v, "IMathPoint")) return o.Add("point", Ask(v, "IMathPoint", "ArrayData"));
            if (Is(v, "IBody2")) return o.Add("body", Ask(v, "IBody2", "Name"));
            if (Is(v, "IComponent2")) return o.Add("component", Ask(v, "IComponent2", "Name2"));
            if (Is(v, "IRefPlane")) return o.Add("plane", Ask(v, "IRefPlane", "Transform"));
            if (Is(v, "IRefAxis")) return o.Add("axis", Ask(v, "IRefAxis", "GetRefAxisParams"));
            foreach (string face in new[] { "ISketchContour", "ISketchRegion", "ISketchRelation", "IMate2", "IMateEntity2" })
                if (Is(v, face)) return depth > 1 ? (object)o.Add("object", face) : Dump(v, Face(face), depth + 1);
            if (Is(v, "ISketch")) return o.Add("object", "ISketch");
            string[] faces = _types.Where(t => t.Key.StartsWith("I", StringComparison.Ordinal) && t.Value.IsInstanceOfType(v)).Select(t => t.Key).ToArray();
            return o.Add("object", string.Join(",", faces));
        }

        private object Edge(object edge)
        {
            JObj o = new JObj();
            object curveParams = Ask(edge, "IEdge", "GetCurveParams2");
            o.Add("edge", curveParams);
            try
            {
                object curve = Get(edge, "IEdge", "GetCurve");
                object kind = Get(curve, "ICurve", "Identity");
                o.Add("curve", kind);
                if ((bool)Get(curve, "ICurve", "IsLine")) o.Add("line", Ask(curve, "ICurve", "LineParams"));
                if ((bool)Get(curve, "ICurve", "IsCircle")) o.Add("circle", Ask(curve, "ICurve", "CircleParams"));
                JArr p = curveParams as JArr;
                if (p != null && p.Count > 7) o.Add("middle", Middle(curve, p));
            }
            catch (Exception ex) { o.Add("curve_error", Error(ex)); }
            return o;
        }

        /// <summary>
        /// The point halfway along an edge. The curve can count from another place than the edge does, so the way there is
        /// measured from the edge's start; the edge's end shows in which direction to go.
        /// </summary>
        private object Middle(object curve, JArr p)
        {
            double[] v = p.Cast<object>().Take(8).Select(x => Convert.ToDouble(x)).ToArray();
            double start = Convert.ToDouble(Get(curve, "ICurve", "ReverseEvaluate", v[0], v[1], v[2])), length = v[7] - v[6];
            foreach (double way in new[] { length, -length })
            {
                double[] end = ((System.Collections.IEnumerable)Get(curve, "ICurve", "Evaluate2", start + way, 0)).Cast<object>().Take(3).Select(x => Convert.ToDouble(x)).ToArray();
                if (Enumerable.Range(0, 3).All(i => Math.Abs(end[i] - v[i + 3]) < 1e-7)) return Ask(curve, "ICurve", "Evaluate2", start + way / 2, 0);
            }
            return null;
        }

        private object FaceOf(object face)
        {
            JObj o = new JObj().Add("face", Ask(face, "IFace2", "GetArea")).Add("normal", Ask(face, "IFace2", "Normal")).Add("box", Ask(face, "IFace2", "GetBox"));
            try
            {
                object surface = Get(face, "IFace2", "GetSurface");
                o.Add("surface", Ask(surface, "ISurface", "Identity"));
                foreach (string kind in new[] { "Plane", "Cylinder", "Cone", "Sphere", "Torus" })
                    if ((bool)Get(surface, "ISurface", "Is" + kind)) o.Add(kind.ToLowerInvariant(), Ask(surface, "ISurface", kind + "Params"));
                Array triangles = Get(face, "IFace2", "GetTessTriangles", true) as Array;
                if (triangles != null && triangles.Length >= 9) o.Add("triangle", new JArr(triangles.Cast<object>().Take(9).Select(x => Value(x, 0)).ToArray()));
            }
            catch (Exception ex) { o.Add("surface_error", Error(ex)); }
            return o;
        }

        private static bool OnlyAsks(MethodInfo m)
        {
            string name = m.IsSpecialName ? m.Name.Substring(4) : m.Name;
            if (m.IsSpecialName && !m.Name.StartsWith("get_", StringComparison.Ordinal)) return false;
            if (!m.IsSpecialName && !Regex.IsMatch(name, "^(Get|Is|Has)[A-Z]")) return false;
            // IGetThing gives the same as GetThing, through a pointer.
            if (Regex.IsMatch(name, "^I[A-Z]")) return false;
            // SolidWorks 35.0.0 has an access violation inside this one, in sldapiu.dll.
            if (name == "ExcludedFaces" && m.DeclaringType.Name == "IFlatPatternFeatureData") return false;
            if (!m.IsSpecialName && Regex.IsMatch(name, "Select(ion)?$|Preview|Edit|Dialog|Set[A-Z]|Release|Create")) return false;
            ParameterInfo[] wants = m.GetParameters();
            return (m.ReturnType != typeof(void) || wants.Any(IsAnswer)) && wants.All(p => IsAnswer(p) || !p.ParameterType.IsByRef && !p.ParameterType.IsPointer);
        }

        /// <summary>A parameter the API fills in. A reference to a number with a fraction is the start of a list instead, and is not safe to pass.</summary>
        private static bool IsAnswer(ParameterInfo p)
        {
            Type t = p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : null;
            return t == typeof(object) || t == typeof(int) || t == typeof(bool) || t == typeof(string);
        }

        /// <summary>Call a member that answers through its parameters, after at most one yes or no.</summary>
        private object TryAnswers(MethodInfo m, object target, int depth, bool? told)
        {
            ParameterInfo[] wants = m.GetParameters();
            object[] args = wants.Select(p => !IsAnswer(p) ? told : p.ParameterType.GetElementType() == typeof(int) ? (object)0 : p.ParameterType.GetElementType() == typeof(bool) ? (object)false : null).ToArray();
            try
            {
                object returned = m.Invoke(target, args);
                JObj o = new JObj();
                if (m.ReturnType != typeof(void)) o.Add("returned", Value(returned, depth));
                for (int i = 0; i < wants.Length; i++) if (IsAnswer(wants[i])) o.Add(wants[i].Name, Value(args[i], depth));
                return o;
            }
            catch (TargetInvocationException ex) { return Error(ex.InnerException ?? ex); }
            catch (Exception ex) { return Error(ex); }
        }

        /// <summary>Everything an object answers without being told anything but yes, no, or a place in a list.</summary>
        private JObj Dump(object target, Type face, int depth)
        {
            JObj o = new JObj().Add("interface", face.Name);
            JArr notAsked = new JArr();
            List<object> items = new List<object>();
            foreach (MethodInfo m in face.GetMethods().Where(OnlyAsks).OrderBy(m => m.GetParameters().Length))
            {
                string name = m.IsSpecialName ? m.Name.Substring(4) : m.Name;
                _asked = face.Name + "." + name;
                Type[] wants = m.GetParameters().Select(p => p.ParameterType).ToArray();
                if (m.GetParameters().Any(IsAnswer))
                {
                    Type[] told = m.GetParameters().Where(p => !IsAnswer(p)).Select(p => p.ParameterType).ToArray();
                    if (told.Length == 0) o.Add(name, TryAnswers(m, target, depth, null));
                    else if (told.Length == 1 && told[0] == typeof(bool))
                        o.Add(name + "(true)", TryAnswers(m, target, depth, true)).Add(name + "(false)", TryAnswers(m, target, depth, false));
                    else notAsked.Add(name);
                }
                else if (wants.Length == 0)
                {
                    object raw = null;
                    try { raw = m.Invoke(target, null); o.Add(name, Value(raw, depth)); }
                    catch (TargetInvocationException ex) { o.Add(name, Error(ex.InnerException ?? ex)); }
                    catch (Exception ex) { o.Add(name, Error(ex)); }
                    // A chamfer, for one, says for each of its edges whether it is flipped.
                    if ((name == "Edges" || name == "Faces") && raw is Array) items.AddRange(((Array)raw).Cast<object>().Take(50));
                }
                else if (wants.Length == 1 && wants[0] == typeof(bool))
                    o.Add(name + "(true)", Try(m, target, depth, true)).Add(name + "(false)", Try(m, target, depth, false));
                else if (wants.Length == 1 && wants[0] == typeof(int))
                {
                    JArr list = new JArr();
                    for (int i = 0; i < 50; i++)
                    {
                        object raw;
                        try { raw = m.Invoke(target, new object[] { i }); }
                        catch (TargetInvocationException ex) { list.Add(Error(ex.InnerException ?? ex)); break; }
                        if (raw == null) { list.Add(null); break; }
                        list.Add(Value(raw, depth));
                        if (name.Contains("Item")) items.Add(raw);
                        // A plain answer does not say where the list ends.
                        else if (!(raw is Array) && raw.GetType().IsValueType && i >= 3) break;
                    }
                    o.Add(name + "(0..)", list);
                }
                else if (wants.Length == 1 && wants[0] == typeof(object) && items.Count > 0)
                    o.Add(name + "(each item)", new JArr(items.Select(x => Try(m, target, depth, x)).ToArray()));
                else notAsked.Add(name + "(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name).ToArray()) + ")");
            }
            if (notAsked.Count > 0) o.Add("not_asked", notAsked);
            return o;
        }

        private object Try(MethodInfo m, object target, int depth, params object[] args)
        {
            try { return Value(m.Invoke(target, args), depth); }
            catch (TargetInvocationException ex) { return Error(ex.InnerException ?? ex); }
            catch (Exception ex) { return Error(ex); }
        }

        // ---- the document ----

        public JObj Document(object doc)
        {
            _doc = doc;
            JObj o = new JObj().Add("recording", 1).Add("solidworks", Ask(_app, "ISldWorks", "RevisionNumber"))
                .Add("title", Ask(doc, "IModelDoc2", "GetTitle")).Add("type", Ask(doc, "IModelDoc2", "GetType"))
                .Add("unsaved_before", Ask(doc, "IModelDoc2", "GetSaveFlag"));
            o.Add("configurations", Ask(doc, "IModelDoc2", "GetConfigurationNames"));
            o.Add("active_configuration", ActiveConfiguration());
            CallLog.Step("units and equations");
            o.Add("units", Units());
            o.Add("equations", Equations());
            JArr features = new JArr();
            try { for (object f = Get(doc, "IModelDoc2", "FirstFeature"); f != null; f = Get(f, "IFeature", "GetNextFeature")) features.Add(Feature(f, 0)); }
            catch (Exception ex) { features.Add(Error(ex)); }
            o.Add("features", features);
            CallLog.Step("bodies and components");
            if (Is(doc, "IPartDoc")) o.Add("bodies", Bodies(doc));
            if (Is(doc, "IAssemblyDoc")) o.Add("components", Components(doc));
            return o.Add("active_configuration_after", ActiveConfiguration()).Add("unsaved_after", Ask(doc, "IModelDoc2", "GetSaveFlag"));
        }

        private object ActiveConfiguration()
        {
            try { return Ask(Get(Get(_doc, "IModelDoc2", "ConfigurationManager"), "IConfigurationManager", "ActiveConfiguration"), "IConfiguration", "Name"); }
            catch (Exception ex) { return Error(ex); }
        }

        private object Units()
        {
            try
            {
                object extension = Get(_doc, "IModelDoc2", "Extension");
                int none = Const("swUserPreferenceOption_e", "swDetailingNoOptionSpecified");
                return new JObj()
                    .Add("length", EnumName("swLengthUnit_e", Get(extension, "IModelDocExtension", "GetUserPreferenceInteger", Const("swUserPreferenceIntegerValue_e", "swUnitsLinear"), none)))
                    .Add("angle", EnumName("swAngleUnit_e", Get(extension, "IModelDocExtension", "GetUserPreferenceInteger", Const("swUserPreferenceIntegerValue_e", "swUnitsAngular"), none)));
            }
            catch (Exception ex) { return Error(ex); }
        }

        private object Equations()
        {
            JArr list = new JArr();
            try
            {
                object m = Get(_doc, "IModelDoc2", "GetEquationMgr");
                int n = (int)Get(m, "IEquationMgr", "GetCount");
                for (int i = 0; i < n; i++)
                    list.Add(new JObj().Add("equation", Ask(m, "IEquationMgr", "Equation", i)).Add("global", Ask(m, "IEquationMgr", "GlobalVariable", i))
                        .Add("value", Ask(m, "IEquationMgr", "Value", i)).Add("suppressed", Ask(m, "IEquationMgr", "Suppression", i))
                        .Add("disabled", Ask(m, "IEquationMgr", "Disabled", i)).Add("angle_unit", Ask(m, "IEquationMgr", "AngularEquationUnits")));
            }
            catch (Exception ex) { list.Add(Error(ex)); }
            return list;
        }

        private JObj Feature(object f, int depth)
        {
            int here = Const("swInConfigurationOpts_e", "swThisConfiguration");
            JObj o = new JObj().Add("name", Ask(f, "IFeature", "Name")).Add("type2", Ask(f, "IFeature", "GetTypeName2")).Add("type", Ask(f, "IFeature", "GetTypeName"))
                .Add("id", Ask(f, "IFeature", "GetID")).Add("suppressed", Ask(f, "IFeature", "IsSuppressed2", here, null))
                .Add("rolled_back", Ask(f, "IFeature", "IsRolledBack")).Add("error_code", Ask(f, "IFeature", "GetErrorCode"));
            CallLog.Step("feature " + Clean(Convert.ToString(o.Get("name"))) + " (" + o.Get("type2") + ")");
            JArr dimensions = Dimensions(f, here);
            if (dimensions.Count > 0) o.Add("dimensions", dimensions);
            Specific(f, o);
            Definition(f, o);
            JArr children = new JArr();
            try
            {
                if (depth < 4)
                    for (object s = Get(f, "IFeature", "GetFirstSubFeature"); s != null; s = Get(s, "IFeature", "GetNextSubFeature")) children.Add(Feature(s, depth + 1));
            }
            catch (Exception ex) { children.Add(Error(ex)); }
            if (children.Count > 0) o.Add("children", children);
            return o;
        }

        private JArr Dimensions(object f, int here)
        {
            JArr list = new JArr();
            try
            {
                for (object d = Get(f, "IFeature", "GetFirstDisplayDimension"); d != null && list.Count < MostItems; d = Get(f, "IFeature", "GetNextDisplayDimension", d))
                {
                    object dim = Get(d, "IDisplayDimension", "GetDimension2", 0);
                    list.Add(new JObj().Add("name", Ask(dim, "IDimension", "FullName")).Add("kind", Ask(dim, "IDimension", "GetType"))
                        .Add("shown_as", Ask(d, "IDisplayDimension", "Type2")).Add("driven", Ask(dim, "IDimension", "DrivenState"))
                        .Add("value", Ask(dim, "IDimension", "GetSystemValue3", here, null)));
                }
            }
            catch (Exception ex) { list.Add(Error(ex)); }
            return list;
        }

        private void Specific(object f, JObj o)
        {
            object s;
            try { s = Get(f, "IFeature", "GetSpecificFeature2"); }
            catch (Exception ex) { o.Add("specific", Error(ex)); return; }
            if (s == null) return;
            if (Is(s, "ISketch")) o.Add("sketch", Sketch(s));
            else o.Add("specific", Value(s, 0));
        }

        private JObj Sketch(object s)
        {
            JObj o = new JObj().Add("is_3d", Ask(s, "ISketch", "Is3D")).Add("model_to_sketch", Ask(s, "ISketch", "ModelToSketchTransform"));
            JArr segments = new JArr();
            try
            {
                foreach (object g in Get(s, "ISketch", "GetSketchSegments") as Array ?? new object[0])
                {
                    JObj one = new JObj().Add("id", Ask(g, "ISketchSegment", "GetID")).Add("kind", Ask(g, "ISketchSegment", "GetType")).Add("construction", Ask(g, "ISketchSegment", "ConstructionGeometry"));
                    foreach (string face in new[] { "ISketchLine", "ISketchArc", "ISketchEllipse", "ISketchParabola", "ISketchSpline", "ISketchText" })
                        if (Is(g, face)) one.Add("shape", Dump(g, Face(face), 1));
                    try { one.Add("curve", Dump(Get(g, "ISketchSegment", "GetCurve"), Face("ICurve"), 1)); } catch (Exception ex) { one.Add("curve", Error(ex)); }
                    segments.Add(one);
                }
            }
            catch (Exception ex) { segments.Add(Error(ex)); }
            o.Add("segments", segments).Add("points", Ask(s, "ISketch", "GetSketchPoints2"))
                .Add("contours", Ask(s, "ISketch", "GetSketchContours")).Add("regions", Ask(s, "ISketch", "GetSketchRegions"));
            try { o.Add("relations", Ask(Get(s, "ISketch", "RelationManager"), "ISketchRelationManager", "GetRelations", Const("swSketchRelationFilterType_e", "swAll"))); }
            catch (Exception ex) { o.Add("relations", Error(ex)); }
            return o;
        }

        private void Definition(object f, JObj o)
        {
            object d;
            try { d = Get(f, "IFeature", "GetDefinition"); }
            catch (Exception ex) { o.Add("definition", Error(ex)); return; }
            if (d == null) return;
            JArr all = new JArr();
            foreach (Type face in _featureData.Where(t => t.IsInstanceOfType(d)))
            {
                bool open = false;
                CallLog.Step("  definition " + face.Name);
                object access;
                bool hasAccess = face.GetMethod("AccessSelections") != null;
                try
                {
                    access = hasAccess ? Get(d, face.Name, "AccessSelections", _doc, null) : null;
                    open = access is bool && (bool)access;
                }
                catch (Exception ex) { access = Error(ex); }
                try { all.Add(Dump(d, face, 0).Add("access_selections", access)); }
                finally
                {
                    if (hasAccess) try { Get(d, face.Name, "ReleaseSelectionAccess"); } catch (Exception ex) { if (open) all.Add(Error(ex)); }
                }
            }
            o.Add("definition", all.Count > 0 ? all : Value(d, 0));
        }

        private JArr Bodies(object doc)
        {
            JArr list = new JArr();
            foreach (string kind in new[] { "swSolidBody", "swSheetBody" })
            {
                try
                {
                    foreach (object b in Get(doc, "IPartDoc", "GetBodies2", Const("swBodyType_e", kind), false) as Array ?? new object[0])
                        list.Add(new JObj().Add("name", Ask(b, "IBody2", "Name")).Add("kind", kind).Add("visible", Ask(b, "IBody2", "Visible"))
                            .Add("mass", Ask(b, "IBody2", "GetMassProperties", 1.0)).Add("box", Ask(b, "IBody2", "GetBodyBox"))
                            .Add("sheet_metal", Ask(b, "IBody2", "IsSheetMetal"))
                            .Add("faces", Ask(b, "IBody2", "GetFaceCount")).Add("edges", Ask(b, "IBody2", "GetEdgeCount")));
                }
                catch (Exception ex) { list.Add(Error(ex)); }
            }
            return list;
        }

        private JArr Components(object doc)
        {
            JArr list = new JArr();
            try
            {
                foreach (object c in Get(doc, "IAssemblyDoc", "GetComponents", false) as Array ?? new object[0])
                {
                    JObj o = new JObj().Add("name", Ask(c, "IComponent2", "Name2")).Add("file", Ask(c, "IComponent2", "GetPathName"));
                    foreach (string member in new[] { "ReferencedConfiguration", "Transform2", "IsFixed", "IsSuppressed", "IsHidden", "IsMirrored", "Solving", "IsPatternInstance" })
                        o.Add(member, member == "IsHidden" ? Ask(c, "IComponent2", member, false) : Ask(c, "IComponent2", member));
                    list.Add(o);
                }
            }
            catch (Exception ex) { list.Add(Error(ex)); }
            return list;
        }

        // ---- opening files ----

        /// <summary>Open one file read-only and without questions, record it, and close it. A file that is already open is recorded and left open.</summary>
        public JObj File(string path)
        {
            object doc = Get(_app, "ISldWorks", "GetOpenDocumentByName", path);
            bool ours = doc == null;
            if (ours)
            {
                string end = Path.GetExtension(path).ToLowerInvariant();
                int type = Const("swDocumentTypes_e", end == ".sldasm" ? "swDocASSEMBLY" : "swDocPART");
                int options = Const("swOpenDocOptions_e", "swOpenDocOptions_ReadOnly") | Const("swOpenDocOptions_e", "swOpenDocOptions_Silent");
                object[] args = { path, type, options, "", 0, 0 };
                CallLog.Step("open");
                doc = Get(_app, "ISldWorks", "OpenDoc6", args);
                if (doc == null) throw new InvalidOperationException("SolidWorks did not open it (error " + args[4] + ", warning " + args[5] + ")");
            }
            try { return Document(doc); }
            finally
            {
                if (ours)
                {
                    CallLog.Step("close");
                    Get(_app, "ISldWorks", "CloseDoc", (string)Get(doc, "IModelDoc2", "GetTitle"));
                }
            }
        }
    }
}
