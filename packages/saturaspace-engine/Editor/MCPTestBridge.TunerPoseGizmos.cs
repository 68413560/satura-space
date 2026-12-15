using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SaturaSpace;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static partial class MCPTestBridge
{
    static bool _poseSceneOn;
    static readonly Dictionary<string, Vector2> _poseKnobs = new Dictionary<string, Vector2>();
    static string _poseSliderSel;
    static readonly List<string> _poseDrawn = new List<string>();
    static int _poseDrawnDots;

    static string PoseSelectedId() => _poseSliderSel ?? PoseGizmos.Selected;

    static bool PoseSceneWanted(TunerSession s)
    {
        PoseRestore();
        _poseSceneOn = _poseShown && s != null && StagingOpen().Contains(s.Name) && PoseBoardNow() != null;
        return _poseSceneOn;
    }

    static void PoseSceneGui()
    {
        if (!_poseSceneOn) return;
        ResetTunerGizmoState();
        try { PoseGizmos.Scene(); }
        finally { ResetTunerGizmoState(); }
    }

    static class PoseGizmos
    {
        sealed class Part
        {
            public int third = -1;
            public string name;
            public Vector3 at, from, axis;
            public float r, radius;
            public bool line, ring;
            public Vector3[] quad;
        }

        sealed class Item
        {
            public SaturaPoseHandle h;
            public Color c;
            public SaturaPoseFrame f;
            public object val;
            public bool ok, behind, shown, laid, flat, dot;
            public int slot;
            public Vector3 anchor, normal;
            public Vector2 gui, pivot;
            public Rect tag, global;
            public bool layered, isGlobal, reaches, zeroes;
            public Vector3 reach;
            public string name, value, say;
            public float valueW, zoom = 1f;
            public readonly List<Part> parts = new List<Part>();
            public readonly List<Vector2> arms = new List<Vector2>();
        }

        sealed class Drag
        {
            public bool wasSelected, moved;
            public Vector2 down;
            public string id, part, gesture;
            public Vector3 grab, startWorld, startV, axis;
            public Quaternion startRot;
            public float startF;
        }

        sealed class Dot
        {
            public string id, title;
            public Vector3 world;
            public Vector2 gui;
            public Rect label;
            public Color c;
        }

        struct Grip
        {
            public Vector2 at;
            public float r;
            public Color c;
            public bool hot;
        }

        struct Spot
        {
            public Vector2 at;
            public Color c;
        }

        struct Note
        {
            public Vector2 at;
            public string text;
            public Color c;
        }

        static readonly Color[] Palette = { Hex("#ff8a5c"), Hex("#ffd43b"), Hex("#63e6be"), Hex("#74c0fc"), Hex("#e599f7"), Hex("#a9e34b"), Hex("#ffa8a8"), Hex("#66d9e8"), Hex("#ffc078"), Hex("#b197fc"), Hex("#8ce99a"), Hex("#faa2c1") };
        static readonly Color[] AxisColor = { new Color(1f, 0.42f, 0.42f), new Color(0.41f, 0.86f, 0.49f), new Color(0.36f, 0.62f, 1f) };
        static readonly Color Ink = new Color(0.91f, 0.93f, 0.96f);
        static readonly Color Dark = new Color(0.06f, 0.07f, 0.09f);

        static readonly List<Item> items = new List<Item>();
        static readonly List<Dot> dots = new List<Dot>();
        static readonly List<Rect> placed = new List<Rect>();
        static readonly List<Grip> knobs = new List<Grip>();
        static readonly List<Note> notes = new List<Note>();
        static readonly List<Spot> spots = new List<Spot>();
        static readonly List<string> crowd = new List<string>();
        static readonly List<Vector3> arcPoints = new List<Vector3>();
        static readonly Dictionary<string, float> widths = new Dictionary<string, float>();
        static readonly Dictionary<string, float> valueWidths = new Dictionary<string, float>();
        static readonly GUIContent content = new GUIContent();
        static string selId, lastHover, lastPart, hoverPart, lastThrown;
        static Drag drag;
        static Item hover;
        static Dot dotHover;
        static SaturaPoseBoard board;
        static Event ev;
        static Camera cam;
        static float viewW = 400f, viewH = 600f;
        static int movers;
        static float dim = 1f;
        static char wideDigit;
        static Vector2 mouse;
        static GUIStyle small, bold, tiny;
        static FieldInfo previousNearest;
        static bool previousLooked;
        const int ControlId = 0x5C0051A1;

        public static string Selected => selId;
        public static bool World
        {
            get => SessionState.GetBool("SaturaPose.World", false);
            set => SessionState.SetBool("SaturaPose.World", value);
        }
        public static string SelectedLabel => selId == null ? "" : items.FirstOrDefault(i => i.h.Id == selId)?.h.Label ?? "";

        public static void Deselect()
        {
            if (selId == null && _poseSliderSel == null) return;
            selId = null;
            _poseSliderSel = null;
            drag = null;
            _poseSent.Clear();
        }

        public static void Select(string id, bool slider)
        {
            selId = slider ? null : id;
            _poseSliderSel = slider ? id : null;
            _poseSent.Clear();
        }

        public static bool SelectedAt(out Vector3 at)
        {
            var it = selId != null ? items.FirstOrDefault(i => i.h.Id == selId && i.ok) : null;
            at = it != null ? it.anchor : Vector3.zero;
            return it != null;
        }

        public static bool Hovered(out Vector3 at)
        {
            at = hover != null ? hover.anchor : Vector3.zero;
            return hover != null && hover.ok;
        }

        public static void Idle()
        {
            items.Clear();
            dots.Clear();
            spots.Clear();
            drag = null;
            if (_poseCrowd.Count > 0)
            {
                _poseCrowd.Clear();
                _poseSent.Clear();
            }
            hover = null;
            dotHover = null;
            if (!string.IsNullOrEmpty(_poseHint)) _poseHint = "";
        }

        public static void Scene()
        {
            ev = Event.current;
            if (ev == null) return;
            if (Camera.current) cam = Camera.current;
            if (!cam) return;
            float ppp = Mathf.Max(EditorGUIUtility.pixelsPerPoint, 0.5f);
            viewW = cam.pixelWidth / ppp;
            viewH = cam.pixelHeight / ppp;
            mouse = ev.mousePosition;
            bool gui = false;
            try
            {
                Styles();
                board = PoseBoardNow();
                if (ev.type == EventType.MouseMove && drag != null) Release();
                Collect();
                if (ev.type == EventType.Layout)
                {
                    if (hover != null || dotHover != null || drag != null || selId != null || _poseSliderSel != null)
                    {
                        HandleUtility.AddControl(ControlId, 0f);
                        Quiet();
                    }
                    return;
                }
                if (ev.type == EventType.Repaint)
                {
                    WorldDraw();
                    Handles.BeginGUI();
                    gui = true;
                    TagsGui();
                }
                else WorldInput();
            }
            catch (Exception e)
            {
                if (e is ExitGUIException) throw;
                if (e.Message != lastThrown) Debug.LogException(e);
                lastThrown = e.Message;
            }
            finally
            {
                if (gui) Handles.EndGUI();
            }
        }

        static void Quiet()
        {
            if (!previousLooked)
            {
                previousLooked = true;
                previousNearest = typeof(HandleUtility).GetField("s_PreviousNearestControl", BindingFlags.NonPublic | BindingFlags.Static);
            }
            if (previousNearest != null && previousNearest.FieldType == typeof(int)) previousNearest.SetValue(null, ControlId);
        }

        static void Release()
        {
            drag = null;
            GUIUtility.hotControl = 0;
        }

        static void Styles()
        {
            if (small != null) return;
            small = new GUIStyle { fontSize = 10, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            small.normal.textColor = Color.white;
            bold = new GUIStyle(small) { fontSize = 11, fontStyle = FontStyle.Bold };
            tiny = new GUIStyle(small) { fontSize = 9 };
        }

        static float TW(string text, GUIStyle st)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            string key = (st == bold ? "b" : st == tiny ? "t" : "s") + text;
            if (!widths.TryGetValue(key, out float w))
            {
                content.text = text;
                w = Mathf.Ceil(st.CalcSize(content).x);
                if (widths.Count > 3000) widths.Clear();
                widths[key] = w;
            }
            return w;
        }

        static void Text(Rect r, string text, GUIStyle st, Color c)
        {
            if (string.IsNullOrEmpty(text)) return;
            var old = GUI.contentColor;
            GUI.contentColor = c;
            content.text = text;
            st.Draw(r, content, false, false, false, false);
            GUI.contentColor = old;
        }

        static void Fill(Rect r, Color c, float radius = 4f)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, 0, radius);
        }

        static void Stroke(Rect r, Color c, float radius, float width)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, c, width, radius);
        }

        static void Disc(Vector2 m, float radius, Color c) => Fill(new Rect(m.x - radius, m.y - radius, radius * 2f, radius * 2f), c, radius);

        static void Line2D(Color c, float width, params Vector3[] points)
        {
            Handles.color = c;
            Handles.DrawAAPolyLine(width, points);
        }

        static void Diamond(Vector2 m, float r, Color c)
        {
            Handles.color = c;
            Handles.DrawAAConvexPolygon(new Vector3(m.x, m.y - r), new Vector3(m.x + r, m.y), new Vector3(m.x, m.y + r), new Vector3(m.x - r, m.y));
        }

        static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.white;
        static Color A(Color c, float a) => new Color(c.r, c.g, c.b, a);
        static Color Lit(Color c) => Color.Lerp(c, Color.white, 0.5f);
        static Color Tone(Color c) => dim >= 1f ? c : new Color(c.r, c.g, c.b, c.a * dim);
        static float Num(object v) => v is float f ? f : v is int i ? i : v is bool b ? (b ? 1f : 0f) : 0f;
        static Vector3 Local(SaturaPoseFrame f, Vector3 v) => f.Origin + f.Rotation * Vector3.Scale(v, f.Scale);
        static float Or1(float v) => Mathf.Abs(v) < 1e-9f ? 1f : v;
        static Vector3 Unit(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        static Vector3 ToLocal(SaturaPoseFrame f, Vector3 world)
        {
            var l = Quaternion.Inverse(f.Rotation) * (world - f.Origin);
            return new Vector3(l.x / Or1(f.Scale.x), l.y / Or1(f.Scale.y), l.z / Or1(f.Scale.z));
        }

        static Vector3 MoveAxis(SaturaPoseFrame f, string axes, int i, Quaternion local) => axes.Length != 3 ? Axis(f, i) : World ? Unit(i) : local * Unit(i);

        static Quaternion MoveSpace(SaturaPoseHandle h, SaturaPoseFrame f) => h.Kind == SaturaPoseKind.Transform && h.Target != null ? h.Target.rotation : Spin(h) ?? f.Rotation;

        static Vector3 Axis(SaturaPoseFrame f, int i) => f.Rotation * (Unit(i) * (f.Scale[i] < 0f ? -1f : 1f));

        static float Px(Vector3 p)
        {
            if (cam.orthographic) return cam.orthographicSize * 2f / viewH;
            float d = Vector3.Dot(p - cam.transform.position, cam.transform.forward);
            return Mathf.Max(d, 0.02f) * 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / viewH;
        }

        static Vector3 ViewDir(Vector3 p)
        {
            if (cam.orthographic) return cam.transform.forward;
            var d = p - cam.transform.position;
            return d.sqrMagnitude < 1e-10f ? cam.transform.forward : d.normalized;
        }

        static Vector3 Side(Vector3 dir, Vector3 at)
        {
            var s = Vector3.Cross(dir, ViewDir(at));
            return s.sqrMagnitude < 1e-8f ? cam.transform.up : s.normalized;
        }

        static float DirLength(SaturaPoseFrame f) => Mathf.Clamp(Px(f.Origin) * 46f, 0.03f, 0.14f);

        static Vector3 DirTip(SaturaPoseFrame f, Vector3 v, float length)
        {
            var l = new Vector3(v.x * Mathf.Sign(Or1(f.Scale.x)), v.y * Mathf.Sign(Or1(f.Scale.y)), v.z * Mathf.Sign(Or1(f.Scale.z)));
            if (l.sqrMagnitude < 1e-10f) l = Vector3.forward;
            return f.Origin + f.Rotation * (l.normalized * length);
        }

        static Vector3 DirAt(SaturaPoseFrame f, float turn, float lift, float length)
        {
            float a = turn * Mathf.Deg2Rad, e = lift * Mathf.Deg2Rad;
            return DirTip(f, new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e)), length);
        }

        static Vector3 AngleAt(SaturaPoseFrame f, float deg)
        {
            float r = Mathf.Abs(f.Scale.x) < 1e-6f ? 0.15f : f.Scale.x, a = deg * (f.Scale.y < 0f ? -1f : 1f) * Mathf.Deg2Rad;
            return f.Origin + f.Rotation * new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r);
        }

        static Vector3 RayAt(SaturaPoseFrame f, float v) => f.Origin + f.Rotation * Vector3.forward * (v * Or1(f.Scale.x));

        static Vector3 RingAt(Part p, float deg)
        {
            var n = p.axis.normalized;
            var u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
            var w = Vector3.Cross(n, u);
            float a = deg * Mathf.Deg2Rad;
            return p.at + (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * p.radius;
        }

        static float RingDistance(Part p)
        {
            float best = 1e9f;
            Vector2 prev = HandleUtility.WorldToGUIPoint(RingAt(p, 0f));
            for (int i = 1; i <= 36; i++)
            {
                Vector2 next = HandleUtility.WorldToGUIPoint(RingAt(p, i * 10f));
                best = Mathf.Min(best, HandleUtility.DistancePointToLineSegment(mouse, prev, next));
                prev = next;
            }
            return best;
        }

        static float Depth(Vector3 w) => cam ? Vector3.Dot(w - cam.transform.position, cam.transform.forward) : 0f;

        static float RingHit(Part p, out float depth)
        {
            float best = 1e9f;
            depth = Depth(p.at);
            var pw = RingAt(p, 0f);
            Vector2 prev = HandleUtility.WorldToGUIPoint(pw);
            for (int i = 1; i <= 72; i++)
            {
                var nw = RingAt(p, i * 5f);
                Vector2 next = HandleUtility.WorldToGUIPoint(nw);
                float d = HandleUtility.DistancePointToLineSegment(mouse, prev, next);
                if (d < best)
                {
                    best = d;
                    depth = Depth((pw + nw) * 0.5f);
                }
                (pw, prev) = (nw, next);
            }
            return best;
        }

        static bool picking;

        static readonly Color SupportColor = new Color(0.58f, 0.64f, 0.72f);

        static bool Support(SaturaPoseHandle h) => board != null && board.Supports.Contains(h);

        static float Big(Item it) => it.h.Id == selId || (drag != null && drag.id == it.h.Id) ? 1.6f : 1f;

        static bool Focused(Item it) => hover != null ? hover == it : it.h.Id == selId;

        static bool Opens(string id) => id == selId || id == lastHover;

        static void Collect()
        {
            hover = null;
            hoverPart = null;
            dotHover = null;
            dots.Clear();
            bool editable = PoseEditable(board);
            var group = editable ? PoseGroupNow(board) : null;
            var fresh = new List<Item>();
            if (group != null)
            {
                int n = 0;
                foreach (var h in group.Handles)
                {
                    if (h.Box || h.Slider) continue;
                    var was = items.FirstOrDefault(i => i.h.Id == h.Id);
                    fresh.Add(new Item { h = h, c = Palette[n++ % Palette.Length], tag = was != null ? was.tag : default(Rect), shown = was != null && was.shown, laid = was != null && was.laid, slot = was != null ? was.slot : 0 });
                }
            }
            if (board != null)
                foreach (var h in board.Supports)
                {
                    if (fresh.Any(i => i.h.Id == h.Id)) continue;
                    var was = items.FirstOrDefault(i => i.h.Id == h.Id);
                    fresh.Add(new Item { h = h, c = SupportColor, tag = was != null ? was.tag : default(Rect), shown = was != null && was.shown, laid = was != null && was.laid, slot = was != null ? was.slot : 0 });
                }
            if (_poseSliderSel != null) fresh.RemoveAll(i => !Support(i.h));
            else if (selId != null && fresh.Any(i => i.h.Id == selId)) fresh.RemoveAll(i => i.h.Id != selId && !Support(i.h));
            items.Clear();
            items.AddRange(fresh);
            if (drag != null && !items.Any(i => i.h.Id == drag.id)) drag = null;
            movers = items.Count(i => i.h.Kind == SaturaPoseKind.Point || i.h.Kind == SaturaPoseKind.Transform);
            picking = !items.Any(i => i.h.Id == selId);
            foreach (var it in items)
            {
                Place(it);
                if (!it.ok || (!picking && !(Support(it.h) && it.h.Id != selId))) continue;
                var at = it.h.Kind == SaturaPoseKind.Direction || it.h.Kind == SaturaPoseKind.Angle ? it.f.Origin : it.anchor;
                it.dot = true;
                it.anchor = at;
                it.parts.Clear();
                it.parts.Add(new Part { name = "main", at = at, r = 12f });
                it.gui = HandleUtility.WorldToGUIPoint(at);
            }
            _poseKnobs.Clear();
            foreach (var it in items)
            {
                var knob = it.parts.FirstOrDefault(x => x.name == "main") ?? it.parts.FirstOrDefault();
                if (!it.ok || knob == null) continue;
                var g = HandleUtility.WorldToGUIPoint(knob.at);
                _poseKnobs[it.h.Id] = new Vector2(g.x / Mathf.Max(1f, viewW), g.y / Mathf.Max(1f, viewH));
            }
            LayoutTags();
            Spots(editable ? board.Find(_poseKey) : null);
            Crowd(group);
            var drawn = items.Select(i => i.h.Id).ToList();
            if (!drawn.SequenceEqual(_poseDrawn) || spots.Count != _poseDrawnDots)
            {
                _poseDrawn.Clear();
                _poseDrawn.AddRange(drawn);
                _poseDrawnDots = spots.Count;
                _poseSent.Clear();
            }

            if (board != null && !editable && PoseRunning(board))
            {
                placed.Clear();
                foreach (var k in board.Ordered())
                {
                    if (!k.Holdable || k.Mark == null || k.Wrap) continue;
                    Vector3? at = null;
                    try { at = k.Mark(); }
                    catch { }
                    if (at == null) continue;
                    var p = HandleUtility.WorldToGUIPointWithDepth(at.Value);
                    if (p.z <= 0.01f) continue;
                    var d = new Dot { id = k.Id, title = k.Title, world = at.Value, gui = p, c = string.IsNullOrEmpty(k.Color) ? Color.white : Hex(k.Color) };
                    var r = new Rect(p.x + 10f, p.y - 7f, TW(d.title, tiny) + 10f, 14f);
                    for (int guard = 0; guard < 20; guard++)
                    {
                        bool hit = false;
                        foreach (var q in placed)
                            if (r.Overlaps(q))
                            {
                                r.y = q.yMax + 1f;
                                hit = true;
                                break;
                            }
                        if (!hit) break;
                    }
                    d.label = r;
                    placed.Add(r);
                    dots.Add(d);
                }
            }

            if (drag != null)
            {
                hover = items.FirstOrDefault(i => i.h.Id == drag.id);
                hoverPart = drag.part;
            }
            else
            {
                float best = 1e9f, bestDepth = 1e9f;
                foreach (var it in items)
                {
                    if (!it.ok || it.behind) continue;
                    foreach (var p in it.parts)
                    {
                        Vector2 a = HandleUtility.WorldToGUIPoint(p.at);
                        float d, depth;
                        if (p.ring) d = RingHit(p, out depth);
                        else if (p.line)
                        {
                            Vector2 from = HandleUtility.WorldToGUIPoint(p.from);
                            d = HandleUtility.DistancePointToLineSegment(mouse, from, a);
                            float t = (a - from).sqrMagnitude < 1e-6f ? 1f : Mathf.Clamp01(Vector2.Dot(mouse - from, a - from) / (a - from).sqrMagnitude);
                            depth = Depth(Vector3.Lerp(p.from, p.at, t));
                        }
                        else
                        {
                            d = (a - mouse).magnitude;
                            depth = Depth(p.at);
                        }
                        if (d >= p.r + Slack) continue;
                        d -= (it.h.Id == selId ? 2f : 0f) + (it.h.Id == lastHover && p.name == lastPart ? 3f : 0f);
                        float eps = Mathf.Abs(depth) * 0.002f + 0.0005f;
                        if (depth < bestDepth - eps || (depth <= bestDepth + eps && d < best))
                        {
                            (best, bestDepth) = (d, Mathf.Min(depth, bestDepth));
                            hover = it;
                            hoverPart = p.name;
                        }
                    }
                }
                if (hover == null)
                    foreach (var it in items)
                        if (it.ok && !it.behind && it.shown && Grow(it.tag).Contains(mouse))
                        {
                            hover = it;
                            hoverPart = "tag";
                            break;
                        }
                if (hover == null)
                    foreach (var d in dots)
                        if ((d.gui - mouse).magnitude < 11f + Slack || Grow(d.label).Contains(mouse)) dotHover = d;
            }
            lastHover = hover != null ? hover.h.Id : null;
            lastPart = hoverPart;
            string hint = hover != null ? Describe(hover, hoverPart) : dotHover != null ? "Key pose mark: where the working point was at \u201C" + dotHover.title + "\u201D on the last pass. Click to hold there." : "";
            if (hint != (_poseHint ?? ""))
            {
                _poseHint = hint;
                _poseSent.Clear();
            }
        }

        static float Slack => _tunerHandleTouch ? TunerTouchPickDistance : 0f;

        static Rect Grow(Rect r) => Slack > 0f ? new Rect(r.x - Slack * 0.5f, r.y - Slack * 0.5f, r.width + Slack, r.height + Slack) : r;

        static void Spots(SaturaPoseKey key)
        {
            spots.Clear();
            if (key == null || _poseSliderSel == null) return;
            foreach (var g in key.Groups)
            {
                if (g.Id != _poseGroup) continue;
                Color c = Hex(PoseGroupColor(key, g));
                foreach (var h in g.Handles)
                {
                    if (!h.Slider || h.Frame == null) continue;
                    if (selId != null && items.Any(i => i.h.Id == selId)) continue;
                    if (_poseSliderSel != null && h.Id != _poseSliderSel) continue;
                    Vector3 at;
                    try { at = h.Frame().Origin; }
                    catch (Exception) { continue; }
                    var p = HandleUtility.WorldToGUIPointWithDepth(at);
                    if (p.z <= 0.01f) continue;
                    var gp = new Vector2(p.x, p.y);
                    if (spots.Any(s => s.c == c && (s.at - gp).sqrMagnitude < 9f)) continue;
                    int near = spots.Count(s => s.c != c && (s.at - gp).sqrMagnitude < 9f);
                    spots.Add(new Spot { at = gp + new Vector2(near * 9f, 0f), c = c });
                }
            }
        }

        static bool Crowds(Item a, Item b)
        {
            if ((a.gui - b.gui).magnitude < 24f) return true;
            bool pivots = a.h.Kind == b.h.Kind && (a.h.Kind == SaturaPoseKind.Angle || a.h.Kind == SaturaPoseKind.Distance);
            return pivots && (a.pivot - b.pivot).magnitude < 8f;
        }

        static void Crowd(SaturaPoseGroup group)
        {
            crowd.Clear();
            var live = items.Where(i => i.ok && !i.behind).ToList();
            for (int i = 0; i < live.Count; i++)
                for (int j = i + 1; j < live.Count; j++)
                {
                    if (!Crowds(live[i], live[j])) continue;
                    if (!crowd.Contains(live[i].h.Label)) crowd.Add(live[i].h.Label);
                    if (!crowd.Contains(live[j].h.Label)) crowd.Add(live[j].h.Label);
                }
            if (crowd.SequenceEqual(_poseCrowd)) return;
            _poseCrowd.Clear();
            _poseCrowd.AddRange(crowd);
            _poseSent.Clear();
            if (crowd.Count == 0 || group == null || board == null) return;
            var key = board.Find(_poseKey);
            string where = (board.Staging != null ? board.Staging.name : "") + " › " + (key != null ? key.Title : _poseKey) + " › " + group.Title;
            if (_poseCrowdLogged.Add(where + "|" + string.Join("|", crowd)))
                Debug.LogWarning("[poses] " + where + ": these handles sit on top of each other in the scene view: " + string.Join(", ", crowd) + ". Put handles that are close together into separate subgroups (key.Group(...)), so only one of them shows at a time.");
        }

        static void Place(Item it)
        {
            it.parts.Clear();
            it.arms.Clear();
            it.ok = false;
            it.flat = false;
            it.reaches = false;
            var h = it.h;
            try
            {
                if (h.Kind == SaturaPoseKind.Transform)
                {
                    if (h.Target == null) return;
                    var parent = h.Target.parent;
                    it.f = parent != null ? new SaturaPoseFrame(parent.position, parent.rotation, parent.lossyScale) : SaturaPoseFrame.World;
                    it.val = h.Target.localPosition;
                }
                else
                {
                    if (h.Frame == null) return;
                    it.f = h.Frame();
                    it.val = h.Kind == SaturaPoseKind.Surface ? (object)it.f.Origin : h.Get != null ? h.Get() : null;
                }
                it.say = h.Readout != null ? h.Readout() : null;
                if (h.Reach != null)
                {
                    it.reach = h.Reach();
                    it.reaches = !float.IsNaN(it.reach.x);
                }
            }
            catch (Exception) { return; }
            if (it.val == null) return;
            var f = it.f;
            switch (h.Kind)
            {
                case SaturaPoseKind.Point:
                case SaturaPoseKind.Transform:
                {
                    bool tr = h.Kind == SaturaPoseKind.Transform;
                    var p = tr ? h.Target.position : Local(f, (Vector3)it.val);
                    float u = Px(p) * Big(it);
                    string axes = tr ? "xyz" : h.AxesText ?? "xyz";
                    var space = MoveSpace(h, f);
                    it.anchor = p;
                    it.parts.Add(new Part { name = "main", at = p, r = 9f });
                    foreach (char a in axes)
                    {
                        int ai = "xyz".IndexOf(a);
                        if (ai < 0) continue;
                        var dir = MoveAxis(f, axes, ai, space);
                        it.arms.Add(HandleUtility.WorldToGUIPoint(p + dir * u * 60f));
                        it.parts.Add(new Part { name = a.ToString(), at = p + dir * u * 56f, from = p + dir * u * 8f, r = 10f, line = true });
                    }
                    for (int i0 = 0; i0 < 3; i0++)
                        for (int i1 = i0 + 1; i1 < 3; i1++)
                        {
                            if (axes.IndexOf("xyz"[i0]) < 0 || axes.IndexOf("xyz"[i1]) < 0) continue;
                            Vector3 a0 = MoveAxis(f, axes, i0, space) * u, a1 = MoveAxis(f, axes, i1, space) * u;
                            it.parts.Add(new Part { name = "p" + (3 - i0 - i1), third = 3 - i0 - i1, at = p + (a0 + a1) * 15f, r = 9f, quad = new[] { p + (a0 + a1) * 9f, p + a0 * 21f + a1 * 9f, p + (a0 + a1) * 21f, p + a0 * 9f + a1 * 21f } });
                        }
                    var spin = tr ? movers <= 3 || Opens(h.Id) ? h.Target.rotation : (Quaternion?)null : Spin(h);
                    if (spin is Quaternion sq)
                        for (int i = 0; i < 3; i++)
                            it.parts.Add(new Part { name = "r" + "xyz"[i], at = p, axis = (World ? Quaternion.identity : sq) * Unit(i), radius = u * 66f, r = 8f, ring = true });
                    break;
                }
                case SaturaPoseKind.Direction:
                {
                    it.anchor = DirTip(f, (Vector3)it.val, DirLength(f));
                    it.parts.Add(new Part { name = "main", at = it.anchor, r = 0f });
                    it.arms.Add(HandleUtility.WorldToGUIPoint(f.Origin));
                    float ru = Px(f.Origin) * 50f * Big(it);
                    for (int i = 0; i < 3; i++)
                        it.parts.Add(new Part { name = "r" + "xyz"[i], at = f.Origin, axis = Unit(i), radius = ru, r = 8f, ring = true });
                    break;
                }
                case SaturaPoseKind.Angle:
                {
                    it.anchor = AngleAt(f, Num(it.val));
                    it.parts.Add(new Part { name = "main", at = it.anchor, r = 10f });
                    it.parts.Add(new Part { name = "turn", at = f.Origin, axis = f.Rotation * Vector3.up, radius = Mathf.Abs(Mathf.Abs(f.Scale.x) < 1e-6f ? 0.15f : f.Scale.x), r = 8f, ring = true });
                    it.arms.Add(HandleUtility.WorldToGUIPoint(f.Origin));
                    float lo = Mathf.Min(Mathf.Min(h.Min, h.Max), 0f), hi = Mathf.Max(Mathf.Max(h.Min, h.Max), 0f);
                    int n = Mathf.Clamp(Mathf.CeilToInt((hi - lo) / 30f), 1, 12);
                    for (int i = 0; i <= n; i++) it.arms.Add(HandleUtility.WorldToGUIPoint(AngleAt(f, Mathf.Lerp(lo, hi, i / (float)n))));
                    break;
                }
                case SaturaPoseKind.Distance:
                    if (h.IsThreshold)
                    {
                        float reach = Mathf.Max(Mathf.Abs(h.Max), Mathf.Abs(h.Min)) * Mathf.Abs(Or1(f.Scale.x)), want = Px(f.Origin) * 90f;
                        it.zoom = reach > 1e-9f && reach < want ? Nice(want / reach) : 1f;
                        f.Scale.x = Or1(f.Scale.x) * it.zoom;
                        it.f = f;
                    }
                    it.anchor = RayAt(f, Num(it.val));
                    it.parts.Add(new Part { name = "main", at = it.anchor, r = h.IsThreshold ? 14f : 9f });
                    if (!h.IsThreshold)
                    {
                        float ud = Px(it.anchor) * Big(it);
                        var dd = f.Rotation * Vector3.forward * Mathf.Sign(Or1(f.Scale.x));
                        it.parts.Add(new Part { name = "z", at = it.anchor + dd * ud * 56f, from = it.anchor + dd * ud * 8f, r = 10f, line = true });
                    }
                    it.arms.Add(HandleUtility.WorldToGUIPoint(f.Origin));
                    it.arms.Add(HandleUtility.WorldToGUIPoint(RayAt(f, h.Min)));
                    it.arms.Add(HandleUtility.WorldToGUIPoint(RayAt(f, h.Max)));
                    if (h.IsThreshold)
                    {
                        float radius = (it.anchor - f.Origin).magnitude;
                        it.parts.Add(new Part { name = "ring", at = f.Origin, axis = cam.transform.forward, radius = radius, r = 7f, ring = true });
                        for (int i = 0; i < 4; i++) it.arms.Add(HandleUtility.WorldToGUIPoint(f.Origin + (i < 2 ? cam.transform.right : cam.transform.up) * (radius * (i % 2 == 0 ? 1f : -1f))));
                    }
                    break;
                case SaturaPoseKind.Surface:
                {
                    var p = f.Origin;
                    it.anchor = p;
                    it.normal = SurfNormal(p);
                    it.flat = true;
                    SurfAxes(it.normal, out var ta, out var tb);
                    float u = Px(p) * Big(it);
                    it.parts.Add(new Part { name = "main", at = p, r = 9f });
                    it.arms.Add(HandleUtility.WorldToGUIPoint(p + ta * u * 60f));
                    it.parts.Add(new Part { name = "x", at = p + ta * u * 56f, from = p + ta * u * 8f, r = 10f, line = true });
                    it.arms.Add(HandleUtility.WorldToGUIPoint(p + tb * u * 60f));
                    it.parts.Add(new Part { name = "y", at = p + tb * u * 56f, from = p + tb * u * 8f, r = 10f, line = true });
                    Vector3 a0 = ta * u, a1 = tb * u;
                    it.parts.Add(new Part { name = "p2", third = 2, at = p + (a0 + a1) * 15f, r = 9f, quad = new[] { p + (a0 + a1) * 9f, p + a0 * 21f + a1 * 9f, p + (a0 + a1) * 21f, p + a0 * 9f + a1 * 21f } });
                    break;
                }
                default:
                    it.anchor = f.Origin;
                    break;
            }
            var gp = HandleUtility.WorldToGUIPointWithDepth(it.anchor);
            it.gui = gp;
            it.pivot = h.Kind == SaturaPoseKind.Angle || h.Kind == SaturaPoseKind.Distance || h.Kind == SaturaPoseKind.Direction ? HandleUtility.WorldToGUIPoint(f.Origin) : it.gui;
            it.behind = gp.z <= 0.01f;
            it.ok = true;
        }

        static string Template(SaturaPoseHandle h)
        {
            switch (h.Kind)
            {
                case SaturaPoseKind.Point:
                case SaturaPoseKind.Transform:
                    return string.Join(" \u00B7 ", (h.Kind == SaturaPoseKind.Transform ? "xyz" : h.AxesText ?? "xyz").Select(a => "\u221288.8")) + UnitOf(h);
                case SaturaPoseKind.Direction: return "\u2194 \u2212188\u00B0  \u2195 \u221288\u00B0";
                default:
                {
                    string a = Format(h, h.Min), b = Format(h, h.Max);
                    return a.Length > b.Length ? a : b;
                }
            }
        }

        static string Widest(string text)
        {
            if (wideDigit == '\0')
            {
                float most = 0f;
                for (char d = '0'; d <= '9'; d++)
                {
                    float w = TW(d.ToString(), bold);
                    if (w > most)
                    {
                        most = w;
                        wideDigit = d;
                    }
                }
            }
            var chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] >= '0' && chars[i] <= '9') chars[i] = wideDigit;
            return new string(chars);
        }

        static float ValueWidth(Item it)
        {
            float w = TW(it.value, bold);
            if (!valueWidths.TryGetValue(it.h.Id, out float best))
            {
                if (valueWidths.Count > 2000) valueWidths.Clear();
                best = TW(Widest(Template(it.h)), bold);
            }
            if (w > best) best = w;
            valueWidths[it.h.Id] = best;
            return best;
        }

        static Rect Slot(Item it, int slot, float w, float hgt)
        {
            bool left = (slot & 1) == 1;
            int level = slot >> 1, k = (level + 1) / 2;
            float dy = level == 0 ? 0f : (level % 2 == 1 ? k : -k) * (hgt + 4f), gap = level == 0 ? 18f : 10f;
            return new Rect(left ? it.gui.x - gap - w : it.gui.x + gap, it.gui.y - hgt / 2f + dy, w, hgt);
        }

        static bool Covers(Rect r, Item it)
        {
            foreach (var p in it.parts)
            {
                if (p.quad != null)
                {
                    Vector2 lo = new Vector2(1e9f, 1e9f), hi = new Vector2(-1e9f, -1e9f);
                    foreach (var q in p.quad)
                    {
                        var g = HandleUtility.WorldToGUIPoint(q);
                        lo = Vector2.Min(lo, g);
                        hi = Vector2.Max(hi, g);
                    }
                    if (r.Overlaps(Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y))) return true;
                }
                else if (p.ring)
                {
                    for (int i = 0; i < 24; i++)
                        if (r.Contains(HandleUtility.WorldToGUIPoint(RingAt(p, i * 15f)))) return true;
                }
                else if (p.line)
                {
                    Vector2 a = HandleUtility.WorldToGUIPoint(p.from), b = HandleUtility.WorldToGUIPoint(p.at);
                    for (int i = 0; i <= 8; i++)
                        if (r.Contains(Vector2.Lerp(a, b, i / 8f))) return true;
                }
                else
                {
                    var a = HandleUtility.WorldToGUIPoint(p.at);
                    if (r.Overlaps(new Rect(a.x - 9f, a.y - 9f, 18f, 18f))) return true;
                }
            }
            return false;
        }

        static bool Free(Rect r, Item own, bool strict)
        {
            if (r.x < 4f || r.y < 4f || r.xMax > viewW - 4f || r.yMax > viewH - 4f) return false;
            foreach (var p in placed)
                if (r.x < p.xMax + 2f && r.xMax + 2f > p.x && r.y < p.yMax + 2f && r.yMax + 2f > p.y) return false;
            var wide = new Rect(r.x - 10f, r.y - 10f, r.width + 20f, r.height + 20f);
            var near = new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f);
            foreach (var it in items)
            {
                if (!it.ok || it.behind) continue;
                if (it != own && wide.Contains(it.gui)) return false;
                if ((it == own || strict) && Covers(near, it)) return false;
                if (!strict) continue;
                foreach (var tip in it.arms)
                    for (int i = 1; i <= 4; i++)
                        if (near.Contains(Vector2.Lerp(it.gui, tip, i / 4f))) return false;
            }
            return true;
        }

        static void LayoutTags()
        {
            placed.Clear();
            float middle = viewW / 2f;
            if (board != null && board.Focus != null)
            {
                try { middle = HandleUtility.WorldToGUIPoint(board.Focus()).x; }
                catch { }
            }
            foreach (var it in items.Where(i => i.ok && !i.behind).OrderBy(i => i.gui.y))
            {
                var h = it.h;
                it.shown = _poseLabels || Opens(h.Id);
                if (!it.shown) continue;
                it.name = h.Label != null && h.Label.Length > 30 ? h.Label.Substring(0, 29).TrimEnd() + "\u2026" : h.Label ?? "";
                it.value = h.Influence != null ? Pct(h) : Format(h, it.val);
                it.valueW = it.value.Length > 0 ? ValueWidth(it) : 0f;
                it.layered = h.Global != null && h.SetGlobal != null && h.Id == selId;
                it.isGlobal = !it.layered || IsGlobal(h);
                it.zeroes = h.Zero != null && h.Id == selId;
                float w = 13f + TW(it.name, small) + (it.valueW > 0f ? 6f + it.valueW : 0f) + 9f + (it.layered ? GlobalW() : 0f) + (it.zeroes ? ZeroW() : 0f), hgt = 18f;
                int side = (it.gui.x < middle ? it.gui.x - 18f - w > 4f : it.gui.x + 18f + w > viewW - 4f) ? 1 : 0;
                int chosen = -1;
                if (it.laid && (drag != null || Free(Slot(it, it.slot, w, hgt), it, false))) chosen = it.slot;
                for (int level = 0; level <= 12 && chosen < 0; level++)
                    for (int s = 0; s < 2 && chosen < 0; s++)
                        if (Free(Slot(it, level * 2 + (s == 0 ? side : 1 - side), w, hgt), it, true)) chosen = level * 2 + (s == 0 ? side : 1 - side);
                for (int level = 0; level <= 12 && chosen < 0; level++)
                    for (int s = 0; s < 2 && chosen < 0; s++)
                        if (Free(Slot(it, level * 2 + (s == 0 ? side : 1 - side), w, hgt), it, false)) chosen = level * 2 + (s == 0 ? side : 1 - side);
                var r = Slot(it, chosen < 0 ? side : chosen, w, hgt);
                if (chosen < 0)
                {
                    bool found = false;
                    for (int level = 0; level <= 12 && !found; level++)
                        for (int s = 0; s < 2 && !found; s++)
                        {
                            float dy = (hgt / 2f + 16f + level * (hgt + 4f)) * (s == 0 ? 1f : -1f);
                            var c = new Rect(Mathf.Clamp(it.gui.x - w / 2f, 4f, Mathf.Max(4f, viewW - w - 4f)), it.gui.y + dy - hgt / 2f, w, hgt);
                            if (Free(c, it, false))
                            {
                                r = c;
                                found = true;
                            }
                        }
                    if (found)
                    {
                        it.laid = false;
                        it.tag = r;
                        placed.Add(r);
                        continue;
                    }
                }
                if (chosen < 0)
                {
                    it.shown = false;
                    it.laid = false;
                    continue;
                }
                it.slot = chosen;
                it.laid = true;
                it.tag = r;
                placed.Add(r);
            }
        }

        static Quaternion? Spin(SaturaPoseHandle h)
        {
            if (h.Rotation == null || h.SetRotation == null) return null;
            try { return h.Rotation(); }
            catch (Exception) { return null; }
        }

        static float Pct01(SaturaPoseHandle h)
        {
            try { return Mathf.Clamp01(h.Influence()); }
            catch (Exception) { return 1f; }
        }

        static bool IsGlobal(SaturaPoseHandle h)
        {
            try { return h.Global(); }
            catch (Exception) { return true; }
        }

        static float GlobalW() => 10f + 11f + 4f + TW("Global", small);

        static Rect GlobalRect(Item it) => new Rect(it.tag.xMax - GlobalW() - 2f, it.tag.y, GlobalW() - 4f, it.tag.height);

        static float ZeroW() => 14f + TW("Zero", small);

        static Rect ZeroRect(Item it) => new Rect(it.tag.xMax - (it.layered ? GlobalW() : 0f) - ZeroW() - 2f, it.tag.y + 2f, ZeroW() - 4f, it.tag.height - 4f);

        static string Pct(SaturaPoseHandle h)
        {
            try { return Mathf.RoundToInt(Mathf.Clamp01(h.Influence()) * 100f) + "%"; }
            catch (Exception) { return ""; }
        }

        static string N(float v, int digits) => v.ToString("F" + digits, CultureInfo.InvariantCulture).Replace("-", "\u2212");

        static string UnitOf(SaturaPoseHandle h) => string.IsNullOrEmpty(h.UnitText) ? "" : " " + h.UnitText;

        static string Format(SaturaPoseHandle h, object val)
        {
            switch (h.Kind)
            {
                case SaturaPoseKind.Point:
                case SaturaPoseKind.Transform:
                {
                    var v = (Vector3)val;
                    string axes = h.Kind == SaturaPoseKind.Transform ? "xyz" : h.AxesText ?? "xyz";
                    return string.Join(" \u00B7 ", axes.Select(a => N(v["xyz".IndexOf(a)] * h.Scale, 1))) + UnitOf(h);
                }
                case SaturaPoseKind.Direction:
                {
                    var v = (Vector3)val;
                    float len = v.magnitude;
                    if (len < 1e-6f) return "\u2194 0\u00B0  \u2195 0\u00B0";
                    return "\u2194 " + N(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 0) + "\u00B0  \u2195 " + N(Mathf.Asin(Mathf.Clamp(v.y / len, -1f, 1f)) * Mathf.Rad2Deg, 0) + "\u00B0";
                }
                case SaturaPoseKind.Angle: return N(Num(val), 1) + "\u00B0";
                case SaturaPoseKind.Distance: return N(Num(val) * h.Scale, Mathf.Abs(h.Max * h.Scale) <= 6f ? 2 : 1) + UnitOf(h);
            }
            return "";
        }

        static string Sentence(string text)
        {
            text = (text ?? "").Trim();
            while (text.EndsWith(".", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1);
            return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text.Substring(1) + ". " : "";
        }

        static string Describe(Item it, string part)
        {
            var h = it.h;
            string kind, how;
            string axes = h.Kind == SaturaPoseKind.Transform ? "xyz" : h.AxesText ?? "xyz";
            string from = string.IsNullOrEmpty(h.FromText) ? "" : " (" + h.FromText + ")";
            switch (h.Kind)
            {
                case SaturaPoseKind.Point:
                case SaturaPoseKind.Transform:
                {
                    bool tr = h.Kind == SaturaPoseKind.Transform;
                    kind = tr ? "Transform" : "Point";
                    string free = axes.Length == 2 ? "in the " + axes.ToUpperInvariant() + " plane" : axes.Length == 1 ? "along " + axes.ToUpperInvariant() : "freely";
                    if (part != null && part.Length == 2 && part[0] == 'r') how = "Drag this ring to rotate around " + char.ToUpperInvariant(part[1]);
                    else if (part != null && part.Length == 1) how = "Drag this arrow to move along " + part.ToUpperInvariant() + " only";
                    else if (part != null && part.Length == 2 && part[0] == 'p') how = "Drag the square to move in the " + "xyz".Replace("xyz"[part[1] - '0'].ToString(), "").ToUpperInvariant() + " plane only";
                    else how = "Drag the centre square to move it " + free + ", an arrow along one axis, a square in a plane" + (tr ? ", a ring to rotate" : "");
                    break;
                }
                case SaturaPoseKind.Direction:
                    kind = "Direction";
                    how = part != null && part.Length == 2 && part[0] == 'r' ? "Drag this ring to turn the arrow around " + char.ToUpperInvariant(part[1]) : "Drag a ring to turn the arrow around that axis";
                    break;
                case SaturaPoseKind.Angle:
                    kind = "Angle";
                    how = "Drag the knob along the arc. The dotted line is 0\u00B0" + from + ", the thin arc is the allowed range, " + N(h.Min, 0) + "\u00B0 to " + N(h.Max, 0) + "\u00B0";
                    break;
                case SaturaPoseKind.Distance:
                    if (h.IsThreshold)
                    {
                        kind = "Threshold";
                        how = "Drag the knob or the ring to resize the tolerance around the cross" + from + ", " + Format(h, h.Min) + " to " + Format(h, h.Max) + (it.zoom > 1f ? ". The ring is drawn " + N(it.zoom, 0) + " times larger to be grabbed, the thin inner ring is its real size" : "") + ". The pose stays, the verdict changes" + (string.IsNullOrEmpty(it.say) ? "" : " (" + it.say + ")");
                    }
                    else
                    {
                        kind = "Distance";
                        how = "Drag the knob along the ruler, " + Format(h, h.Min) + " to " + Format(h, h.Max) + ". The long tick is zero" + from;
                    }
                    break;
                default:
                    kind = "Surface point";
                    how = "Drag an arrow or the square: the point slides along the surface it sits on";
                    break;
            }
            string value = Format(h, it.val);
            string says = h.IsThreshold || string.IsNullOrEmpty(it.say) ? "" : " " + Sentence(it.say).TrimEnd();
            return kind + ": " + Sentence(h.Label + (value.Length > 0 ? " = " + value : "")) + Sentence(h.HintText) + how + "." + says;
        }

        static void Knob(Vector3 p, float radius, Color c, bool hot)
        {
            var g = HandleUtility.WorldToGUIPointWithDepth(p);
            if (g.z > 0.01f) knobs.Add(new Grip { at = g, r = radius, c = Tone(c), hot = hot });
        }

        static void Say(Vector3 p, string text, Color c, Vector2 shift)
        {
            if (string.IsNullOrEmpty(text)) return;
            var g = HandleUtility.WorldToGUIPointWithDepth(p);
            if (g.z > 0.01f) notes.Add(new Note { at = new Vector2(g.x, g.y) + shift, text = text, c = c });
        }

        static Vector2 Away(Vector3 from, Vector3 to, float points)
        {
            Vector2 d = HandleUtility.WorldToGUIPoint(to) - HandleUtility.WorldToGUIPoint(from);
            return d.sqrMagnitude < 1e-6f ? new Vector2(0f, points) : d.normalized * points;
        }

        static void RingDraw(Part a, Color col, bool on)
        {
            var view = ViewDir(a.at);
            var front = new List<Vector3>();
            var back = new List<Vector3>();
            var prev = RingAt(a, 0f);
            for (int i = 1; i <= 72; i++)
            {
                var next = RingAt(a, i * 5f);
                bool isFront = Vector3.Dot((prev + next) * 0.5f - a.at, view) <= 0f;
                if (isFront)
                {
                    Line(prev, next, A(Color.black, 0.55f), on ? 10f : 8f);
                    front.Add(prev);
                    front.Add(next);
                }
                else back.Add(prev);
                if (!isFront) back.Add(next);
                prev = next;
            }
            for (int i = 0; i + 1 < back.Count; i += 2) Line(back[i], back[i + 1], A(col, on ? 0.5f : 0.35f), 2.5f);
            for (int i = 0; i + 1 < front.Count; i += 2) Line(front[i], front[i + 1], on ? Lit(col) : col, on ? 7f : 5f);
        }

        static void Disc3(Vector3 p, Color c)
        {
            Handles.color = Tone(c);
            Handles.DrawSolidDisc(p, ViewDir(p), Px(p) * 3f);
        }

        static void Cone(Vector3 p, Vector3 dir, float points, Color c)
        {
            if (dir.sqrMagnitude < 1e-10f) return;
            Handles.color = Tone(c);
            Handles.ConeHandleCap(0, p, Quaternion.LookRotation(dir), Px(p) * points, EventType.Repaint);
        }

        static bool InFront(ref Vector3 a, ref Vector3 b)
        {
            if (!cam || cam.orthographic) return true;
            var f = cam.transform.forward;
            var o = cam.transform.position + f * (cam.nearClipPlane + 0.002f);
            float da = Vector3.Dot(a - o, f), db = Vector3.Dot(b - o, f);
            if (da < 0f && db < 0f) return false;
            if (da < 0f) a = Vector3.Lerp(a, b, da / (da - db));
            else if (db < 0f) b = Vector3.Lerp(a, b, da / (da - db));
            return true;
        }

        static void Poly(float width, Vector3[] pts)
        {
            bool cut = false;
            for (int i = 0; i + 1 < pts.Length && !cut; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                if (!InFront(ref a, ref b) || a != pts[i] || b != pts[i + 1]) cut = true;
            }
            if (!cut && _poseFree.Count == 0)
            {
                Handles.DrawAAPolyLine(width, pts);
                return;
            }
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                if (InFront(ref a, ref b)) Handles.DrawLine(a, b, width);
            }
        }

        static void Line(Vector3 a, Vector3 b, Color c, float width)
        {
            if (!InFront(ref a, ref b)) return;
            Handles.color = Tone(c);
            if (_poseFree.Count > 0) Handles.DrawLine(a, b, width);
            else Handles.DrawAAPolyLine(width, a, b);
        }

        static void Dotted(Vector3 a, Vector3 b, Color c)
        {
            if (!InFront(ref a, ref b)) return;
            Handles.color = Tone(c);
            Handles.DrawDottedLine(a, b, 3f);
        }

        static void Circle(Vector3 centre, Vector3 normal, float radius, Color c, float width)
        {
            Handles.color = Tone(c);
            Handles.DrawWireDisc(centre, normal, radius, width);
        }

        static void Cross(Vector3 p, Color c, float points)
        {
            float u = Px(p) * points;
            Vector3 r = cam.transform.right * u, up = cam.transform.up * u;
            Line(p - r, p + r, A(Color.black, 0.5f), 3.5f);
            Line(p - up, p + up, A(Color.black, 0.5f), 3.5f);
            Line(p - r, p + r, c, 1.5f);
            Line(p - up, p + up, c, 1.5f);
        }

        static void Tick(Vector3 p, Vector3 side, float points, Color c, float width)
        {
            var s = side * (Px(p) * points);
            Line(p - s, p + s, c, width);
        }

        static void Arc(SaturaPoseFrame f, float from, float to, Color c, float width)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(to - from) / 6f) + 1);
            arcPoints.Clear();
            for (int i = 0; i < n; i++) arcPoints.Add(AngleAt(f, from + (to - from) * i / (n - 1)));
            Handles.color = Tone(c);
            Poly(width, arcPoints.ToArray());
        }

        static void Sweep(SaturaPoseFrame f, float length, float turn0, float lift0, float turn1, float lift1, Color c, float width)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(turn1 - turn0), Mathf.Abs(lift1 - lift0)) / 6f) + 1);
            arcPoints.Clear();
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                arcPoints.Add(DirAt(f, Mathf.Lerp(turn0, turn1, t), Mathf.Lerp(lift0, lift1, t), length));
            }
            Handles.color = c;
            Poly(width, arcPoints.ToArray());
        }

        static float Nice(float v)
        {
            float pow = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(Mathf.Max(v, 1e-6f)))), m = v / pow;
            return (m <= 1f ? 1f : m <= 2f ? 2f : m <= 5f ? 5f : 10f) * pow;
        }

        static float Step(float span, int most)
        {
            float raw = Mathf.Max(Mathf.Abs(span), 1e-6f) / most;
            float pow = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(raw))), m = raw / pow;
            return (m <= 1f ? 1f : m <= 2f ? 2f : m <= 5f ? 5f : 10f) * pow;
        }

        static void WorldDraw()
        {
            Handles.zTest = CompareFunction.Always;
            if (board != null && board.Draw != null)
            {
                try { board.Draw(); }
                catch (Exception e)
                {
                    if (e.Message != lastThrown) Debug.LogException(e);
                    lastThrown = e.Message;
                }
                Handles.matrix = Matrix4x4.identity;
                Handles.zTest = CompareFunction.Always;
            }
            knobs.Clear();
            notes.Clear();
            for (int i = 1; i < dots.Count; i++) Dotted(dots[i - 1].world, dots[i].world, A(Color.white, 0.35f));
            Item top = null;
            dim = hover != null ? 0.4f : 1f;
            foreach (var it in items)
            {
                if (!it.ok || it.behind) continue;
                if (Focused(it)) top = it;
                else Draw(it, false);
            }
            dim = 1f;
            if (top != null) Draw(top, true);
        }

        static void Draw(Item it, bool focus)
        {
            var h = it.h;
            var f = it.f;
            var c = it.c;
            bool hot = hover == it;
            string part = hot ? hoverPart : null;
            bool grip = part == "main" || part == "tag";
            float knob = grip ? 8.5f : focus ? 7.5f : 6.5f;
            var kc = c;
            if (it.reaches && h.Kind == SaturaPoseKind.Point && Vector3.Distance(it.reach, it.anchor) > Px(it.anchor) * 6f)
            {
                Handles.color = Tone(A(c, 0.95f));
                Vector3 ra = it.reach, rb = it.anchor;
                if (InFront(ref ra, ref rb)) Handles.DrawDottedLine(ra, rb, 5f);
                Disc3(it.reach, c);
            }
            if (it.dot)
            {
                Knob(it.anchor, hot ? 8f : 6f, c, hot);
                return;
            }
            switch (h.Kind)
            {
                case SaturaPoseKind.Point:
                case SaturaPoseKind.Transform:
                case SaturaPoseKind.Surface:
                {
                    var p = it.anchor;
                    float u = Px(p) * Big(it);
                    foreach (var a in it.parts)
                    {
                        bool on = part == a.name;
                        if (a.ring)
                        {
                            var col = AxisColor["xyz".IndexOf(a.name[1])];
                            RingDraw(a, col, on);
                        }
                        else if (a.quad != null)
                        {
                            var col = AxisColor[Mathf.Clamp(a.third, 0, 2)];
                            Handles.color = Color.white;
                            Handles.DrawSolidRectangleWithOutline(a.quad, A(col, on ? 0.5f : 0.16f), on ? Lit(col) : A(col, 0.85f));
                        }
                        else if (a.line)
                        {
                            var col = AxisColor["xyz".IndexOf(a.name)];
                            col = on ? Lit(col) : A(col, focus ? 1f : 0.8f);
                            var dir = (a.at - p).normalized;
                            Line(p + dir * u * 8f, a.at - dir * u * 6f, col, on ? 4f : focus ? 3f : 2.5f);
                            Cone(a.at - dir * u * 4f, dir, (on ? 14f : 11f) * Big(it), col);
                        }
                    }
                    {
                        bool on = part == "main";
                        float s = u * 4.5f;
                        Vector3 r = cam.transform.right * s, up = cam.transform.up * s;
                        Handles.color = Color.white;
                        Handles.DrawSolidRectangleWithOutline(new[] { p - r - up, p + r - up, p + r + up, p - r + up }, on ? A(Color.white, 0.9f) : A(Ink, 0.35f), on ? Color.white : A(Ink, 0.9f));
                    }
                    break;
                }
                case SaturaPoseKind.Direction:
                {
                    var tip = it.anchor;
                    var o = f.Origin;
                    var dir = (tip - o).normalized;
                    float u = Px(tip);
                    foreach (var a in it.parts)
                    {
                        if (!a.ring) continue;
                        bool on = part == a.name;
                        var col = AxisColor["xyz".IndexOf(a.name[1])];
                        RingDraw(a, col, on);
                    }
                    Line(o, tip - dir * u * 9f, c, focus ? 3.5f : 3f);
                    Cone(tip - dir * u * 5f, dir, focus ? 14f : 13f, c);
                    break;
                }
                case SaturaPoseKind.Angle:
                {
                    float val = Num(it.val);
                    var o = f.Origin;
                    var turn = it.parts.FirstOrDefault(x => x.name == "turn");
                    if (turn != null)
                    {
                        bool on = part == "turn" || part == "main" || grip;
                        RingDraw(turn, c, on);
                    }
                    Line(o, it.anchor, A(c, focus ? 1f : 0.8f), focus ? 2.5f : 2f);
                    Disc3(it.anchor, c);
                    break;
                }
                case SaturaPoseKind.Distance:
                {
                    var o = f.Origin;
                    var dir = f.Rotation * Vector3.forward * Mathf.Sign(Or1(f.Scale.x));
                    var side = Side(dir, o);
                    bool ring = part == "ring";
                    if (h.IsThreshold)
                    {
                        var n = cam.transform.forward;
                        float radius = (it.anchor - o).magnitude;
                        Handles.color = Tone(A(c, hot ? 0.22f : 0.12f));
                        Handles.DrawSolidDisc(o, n, radius);
                        Circle(o, n, radius, A(Color.black, 0.4f), 4f);
                        Circle(o, n, radius, ring || grip ? Lit(c) : A(c, focus ? 1f : 0.9f), ring || grip ? 3f : 2f);
                        if (it.zoom > 1f)
                        {
                            Circle(o, n, radius / it.zoom, A(Ink, 0.9f), 1f);
                            if (focus) Say(o + cam.transform.up * radius, "\u00D7" + N(it.zoom, 0), c, new Vector2(0f, -10f));
                        }
                        Cross(o, A(Ink, focus ? 0.95f : 0.75f), 3.5f);
                        if (focus) Dotted(o, it.anchor, A(c, 0.9f));
                    }
                    if (!h.IsThreshold)
                    {
                        float ua = Px(it.anchor) * Big(it);
                        bool onZ = part == "z";
                        var zc = onZ ? Lit(c) : A(c, focus ? 1f : 0.85f);
                        Line(it.anchor + dir * ua * 8f, it.anchor + dir * ua * 50f, zc, onZ ? 4f : focus ? 3f : 2.5f);
                        Cone(it.anchor + dir * ua * 52f, dir, (onZ ? 14f : 11f) * Big(it), zc);
                        float sq = ua * 4.5f;
                        Vector3 sr = cam.transform.right * sq, su = cam.transform.up * sq;
                        Handles.color = Color.white;
                        Handles.DrawSolidRectangleWithOutline(new[] { it.anchor - sr - su, it.anchor + sr - su, it.anchor + sr + su, it.anchor - sr + su }, grip ? A(Color.white, 0.9f) : A(Ink, 0.35f), grip ? Color.white : A(Ink, 0.9f));
                        break;
                    }
                    Knob(it.anchor, knob, kc, grip);
                    break;
                }
            }
        }

        static Vector3 SurfNormal(Vector3 p)
        {
            float best = 0.08f;
            var n = Vector3.zero;
            foreach (var d in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
                if (Physics.Raycast(p + d * 0.05f, -d, out var hit, 0.12f, ~(1 << 2), QueryTriggerInteraction.Ignore) && (hit.point - p).magnitude < best)
                    (best, n) = ((hit.point - p).magnitude, hit.normal);
            return n != Vector3.zero ? n : Vector3.up;
        }

        static void SurfAxes(Vector3 n, out Vector3 a, out Vector3 b)
        {
            a = Vector3.Cross(Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward, n).normalized;
            b = Vector3.Cross(n, a).normalized;
        }

        static void EyeFrameGui()
        {
            if (!_poseEyeFramed) return;
            var r = new Rect(_poseEyeFrame.x * viewW, _poseEyeFrame.y * viewH, _poseEyeFrame.width * viewW, _poseEyeFrame.height * viewH);
            var shade = new Color(0f, 0f, 0f, 0.35f);
            if (r.x > 0.5f)
            {
                EditorGUI.DrawRect(new Rect(0f, 0f, r.x, viewH), shade);
                EditorGUI.DrawRect(new Rect(r.xMax, 0f, viewW - r.xMax, viewH), shade);
            }
            if (r.y > 0.5f) EditorGUI.DrawRect(new Rect(r.x, 0f, r.width, r.y), shade);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax, r.width, viewH - r.yMax), shade);
            var line = new Color(1f, 1f, 1f, 0.5f);
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1f), line);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1f, r.width, 1f), line);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 1f, r.height), line);
            EditorGUI.DrawRect(new Rect(r.xMax - 1f, r.y, 1f, r.height), line);
            TrailGui(r);
        }

        static void TrailGui(Rect r)
        {
            if (_poseTrail.Count == 0 || _poseTrailCam == null) return;
            float perDeg = r.height / Mathf.Max(1f, _poseTrailCam.fieldOfView);
            var mid = r.center;
            var ring = new Vector3[49];
            for (int i = 0; i < ring.Length; i++)
            {
                float a = i / 48f * Mathf.PI * 2f;
                ring[i] = new Vector3(mid.x + Mathf.Cos(a) * perDeg, mid.y + Mathf.Sin(a) * perDeg, 0f);
            }
            Line2D(A(Color.white, 0.35f), 1f, ring);
            Line2D(A(Color.white, 0.7f), 1.5f, new Vector3(mid.x - 7f, mid.y), new Vector3(mid.x + 7f, mid.y));
            Line2D(A(Color.white, 0.7f), 1.5f, new Vector3(mid.x, mid.y - 7f), new Vector3(mid.x, mid.y + 7f));
            var path = new Vector3[_poseTrail.Count + 1];
            path[0] = new Vector3(mid.x, mid.y, 0f);
            Vector2 far = mid;
            for (int i = 0; i < _poseTrail.Count; i++)
            {
                var p = mid + _poseTrail[i] * perDeg;
                path[i + 1] = new Vector3(p.x, p.y, 0f);
                if ((p - mid).sqrMagnitude > (far - mid).sqrMagnitude) far = p;
            }
            if (path.Length > 1) Line2D(A(_poseTrailColor, 0.95f), 3f, path);
            Disc(far, 6f, A(Color.black, 0.6f));
            Disc(far, 4.5f, _poseTrailColor);
        }

        static void TagsGui()
        {
            EyeFrameGui();
            foreach (var s in spots)
            {
                Disc(s.at, 5f, A(Color.black, 0.55f));
                Disc(s.at, 3.5f, s.c);
            }
            foreach (var k in knobs)
            {
                Disc(k.at, k.r + (k.hot ? 3.5f : 2f), A(Color.black, 0.55f * k.c.a));
                if (k.hot) Disc(k.at, k.r + 2f, Color.white);
                Disc(k.at, k.r, k.c);
                Disc(k.at - new Vector2(k.r * 0.28f, k.r * 0.3f), k.r * 0.36f, A(Color.white, 0.4f * k.c.a));
            }
            placed.Clear();
            foreach (var n in notes)
            {
                float w = TW(n.text, tiny) + 8f;
                var r = new Rect(n.at.x - w / 2f, n.at.y - 6.5f, w, 13f);
                if (placed.Any(p => p.Overlaps(r))) continue;
                placed.Add(r);
                Fill(r, A(Dark, 0.6f), 6.5f);
                Text(new Rect(r.x + 4f, r.y, w, 13f), n.text, tiny, n.c);
            }
            foreach (var d in dots)
            {
                bool on = dotHover == d;
                Diamond(d.gui, on ? 9f : 7.5f, on ? Color.white : A(Color.black, 0.6f));
                Diamond(d.gui, on ? 6.5f : 5f, d.c);
                Fill(d.label, A(Dark, on ? 0.95f : 0.6f), 7f);
                if (on) Stroke(d.label, d.c, 7f, 1f);
                Text(new Rect(d.label.x + 5f, d.label.y, d.label.width, d.label.height), d.title, tiny, on ? Color.white : d.c);
            }
            foreach (var it in items)
            {
                if (!it.ok || it.behind || !it.shown) continue;
                var r = it.tag;
                var h = it.h;
                it.global = it.layered ? GlobalRect(it) : default(Rect);
                var c = it.c;
                bool hot = hover == it, sel = hot || h.Id == selId;
                Vector2 near = new Vector2(Mathf.Clamp(it.gui.x, r.x + r.height / 2f, r.xMax - r.height / 2f), Mathf.Clamp(it.gui.y, r.y, r.yMax));
                if ((near - it.gui).magnitude > 6f && ((near - it.gui).magnitude > 30f || sel)) Line2D(A(c, sel ? 0.8f : 0.45f), 1f, it.gui, near);
                Fill(r, A(Dark, hot ? 0.95f : 0.8f), r.height / 2f);
                Fill(new Rect(r.x + 5f, r.y + 4f, 3f, r.height - 8f), c, 1.5f);
                float x = r.x + 13f;
                if (sel) Stroke(r, A(c, hot ? 1f : 0.65f), r.height / 2f, 1.2f);
                float wn = TW(it.name, small), th = r.height;
                Text(new Rect(x, r.y, wn + 2f, th), it.name, small, hot ? Color.white : A(Ink, 0.92f));
                if (it.value.Length > 0) Text(new Rect(x + wn + 6f, r.y, it.valueW + 2f, th), it.value, bold, c);
                if (it.layered)
                {
                    var g = it.global;
                    var box = new Rect(g.x + 6f, g.y + (g.height - 11f) / 2f, 11f, 11f);
                    bool onBox = hot && g.Contains(mouse);
                    Fill(box, it.isGlobal ? c : A(Ink, onBox ? 0.25f : 0.12f), 2.5f);
                    Stroke(box, it.isGlobal ? c : A(Ink, onBox ? 0.9f : 0.6f), 2.5f, 1f);
                    if (it.isGlobal)
                    {
                        Line2D(Dark, 1.6f, new Vector2(box.x + 2.5f, box.y + 5.8f), new Vector2(box.x + 4.6f, box.y + 8f));
                        Line2D(Dark, 1.6f, new Vector2(box.x + 4.6f, box.y + 8f), new Vector2(box.x + 8.6f, box.y + 3f));
                    }
                    Text(new Rect(box.xMax + 4f, r.y, TW("Global", small) + 2f, th), "Global", small, it.isGlobal ? A(Ink, 0.92f) : A(Ink, 0.55f));
                }
                if (it.zeroes)
                {
                    var z = ZeroRect(it);
                    bool onZero = hot && z.Contains(mouse);
                    Fill(z, onZero ? A(c, 0.9f) : A(Ink, 0.12f), z.height / 2f);
                    Stroke(z, onZero ? c : A(Ink, 0.55f), z.height / 2f, 1f);
                    Text(new Rect(z.x + 5f, r.y, TW("Zero", small) + 2f, th), "Zero", small, onZero ? Dark : A(Ink, 0.92f));
                }
            }
        }

        static bool OnPlane(Ray ray, Vector3 normal, Vector3 through, out Vector3 at)
        {
            at = default(Vector3);
            float den = Vector3.Dot(ray.direction, normal);
            if (Mathf.Abs(den) < 1e-5f) return false;
            float t = Vector3.Dot(through - ray.origin, normal) / den;
            at = ray.origin + ray.direction * t;
            return t > 0f;
        }

        static bool Along(Ray ray, Vector3 origin, Vector3 dir, out Vector3 at)
        {
            at = default(Vector3);
            var w = origin - ray.origin;
            float b = Vector3.Dot(dir, ray.direction), den = 1f - b * b;
            if (den < 1e-5f) return false;
            at = origin + dir * ((b * Vector3.Dot(w, ray.direction) - Vector3.Dot(w, dir)) / den);
            return true;
        }

        static float Round(float v, float span)
        {
            float step = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(Mathf.Max(Mathf.Abs(span), 1e-6f))) - 3f);
            return Mathf.Round(v / step) * step;
        }

        static void Put(Item it, object value, string gesture)
        {
            PoseWatchNext(it.h, gesture);
            PoseShowMoment(board, it.h, false);
            var err = PoseSet(board, it.h, value, gesture);
            if (err != null) _poseError = err;
            it.val = value;
            PoseChanged(it.h, false);
        }

        static bool Solve(bool probe, out Vector3 at)
        {
            at = default(Vector3);
            var d = drag;
            var it = items.FirstOrDefault(i => i.h.Id == d.id);
            if (it == null) return false;
            var h = it.h;
            if (d.part == "tag")
            {
                at = it.anchor;
                if (probe || h.SetInfluence == null) return true;
                float w = Mathf.Clamp01(Mathf.Round((d.startF + (mouse.x - d.down.x) / 200f) * 100f) / 100f);
                var werr = PoseSetInfluence(board, h, w, d.gesture);
                if (werr != null) _poseError = werr;
                return true;
            }
            var f = it.f;
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            switch (h.Kind)
            {
                case SaturaPoseKind.Point:
                case SaturaPoseKind.Transform:
                {
                    bool tr = h.Kind == SaturaPoseKind.Transform;
                    if ((tr || h.SetRotation != null) && d.part.Length == 2 && d.part[0] == 'r')
                    {
                        if (!OnPlane(ray, d.axis, d.startWorld, out at)) return false;
                        if (probe) return true;
                        float turn = Vector3.SignedAngle(d.grab - d.startWorld, at - d.startWorld, d.axis);
                        var world = Quaternion.AngleAxis(turn, d.axis) * d.startRot;
                        if (!tr)
                        {
                            var rerr = PoseSetRotation(board, h, world, d.gesture);
                            if (rerr != null) _poseError = rerr;
                            PoseChanged(h, false);
                            return true;
                        }
                        var parent = h.Target.parent;
                        PoseSetTransform(board, h, h.Target.localPosition, parent != null ? Quaternion.Inverse(parent.rotation) * world : world, d.gesture);
                        return true;
                    }
                    string axes = tr ? "xyz" : h.AxesText ?? "xyz";
                    bool plane = d.part.Length == 2 && d.part[0] == 'p';
                    if (d.part == "main" || plane)
                    {
                        var n = plane ? MoveAxis(f, axes, d.part[1] - '0', MoveSpace(h, f)) : axes.Length == 2 ? Axis(f, "xyz".IndexOf("xyz".Replace(axes[0].ToString(), "").Replace(axes[1].ToString(), ""))) : cam.transform.forward;
                        if (!OnPlane(ray, n, d.startWorld, out at)) return false;
                    }
                    else if (!Along(ray, d.startWorld, MoveAxis(f, axes, "xyz".IndexOf(d.part), MoveSpace(h, f)), out at)) return false;
                    if (probe) return true;
                    var l = ToLocal(f, Local(f, d.startV) + at - d.grab);
                    var v = new Vector3(Round(l.x, 0.5f), Round(l.y, 0.5f), Round(l.z, 0.5f));
                    for (int i = 0; i < 3; i++)
                        if (axes.IndexOf("xyz"[i]) < 0) v[i] = d.startV[i];
                    if (tr) PoseSetTransform(board, h, v, h.Target.localRotation, d.gesture);
                    else Put(it, v, d.gesture);
                    return true;
                }
                case SaturaPoseKind.Direction when d.part.Length == 2 && d.part[0] == 'r':
                {
                    if (!OnPlane(ray, d.axis, d.startWorld, out at)) return false;
                    if (probe) return true;
                    float turn = Vector3.SignedAngle(d.grab - d.startWorld, at - d.startWorld, d.axis);
                    var sv = d.startV.sqrMagnitude > 1e-12f ? d.startV : Vector3.forward;
                    var signs = new Vector3(Mathf.Sign(Or1(f.Scale.x)), Mathf.Sign(Or1(f.Scale.y)), Mathf.Sign(Or1(f.Scale.z)));
                    var world = f.Rotation * Vector3.Scale(sv, signs);
                    var l = Vector3.Scale(Quaternion.Inverse(f.Rotation) * (Quaternion.AngleAxis(turn, d.axis) * world), signs);
                    Put(it, new Vector3(Round(l.x, 0.5f), Round(l.y, 0.5f), Round(l.z, 0.5f)), d.gesture);
                    return true;
                }
                case SaturaPoseKind.Direction:
                {
                    float L = DirLength(f);
                    var oc = ray.origin - f.Origin;
                    float b = Vector3.Dot(oc, ray.direction), c = Vector3.Dot(oc, oc) - L * L, disc = b * b - c;
                    if (disc >= 0f)
                    {
                        float root = Mathf.Sqrt(disc);
                        Vector3 p1 = ray.origin + ray.direction * (-b - root), p2 = ray.origin + ray.direction * (-b + root), now = DirTip(f, (Vector3)it.val, L);
                        at = (p1 - now).magnitude <= (p2 - now).magnitude + L * 0.35f ? p1 : p2;
                    }
                    else at = f.Origin + (ray.origin + ray.direction * -b - f.Origin).normalized * L;
                    if (probe) return true;
                    var l = Quaternion.Inverse(f.Rotation) * (at - f.Origin);
                    l = new Vector3(l.x * Mathf.Sign(Or1(f.Scale.x)), l.y * Mathf.Sign(Or1(f.Scale.y)), l.z * Mathf.Sign(Or1(f.Scale.z))).normalized;
                    float len = d.startV.magnitude > 1e-6f ? d.startV.magnitude : 1f;
                    Put(it, new Vector3(Round(l.x * len, 0.5f), Round(l.y * len, 0.5f), Round(l.z * len, 0.5f)), d.gesture);
                    return true;
                }
                case SaturaPoseKind.Angle:
                {
                    if (!OnPlane(ray, f.Rotation * Vector3.up, f.Origin, out at)) return false;
                    if (probe) return true;
                    var v = at - f.Origin;
                    float a = Mathf.Atan2(Vector3.Dot(v, f.Rotation * Vector3.right), Vector3.Dot(v, f.Rotation * Vector3.forward)) * Mathf.Rad2Deg * (f.Scale.y < 0f ? -1f : 1f), was = Num(it.val);
                    if (f.Scale.x < -1e-6f) a += 180f;
                    while (a - was > 180f) a -= 360f;
                    while (a - was < -180f) a += 360f;
                    Put(it, Mathf.Round(Mathf.Clamp(a, h.Min, h.Max) * 10f) / 10f, d.gesture);
                    return true;
                }
                case SaturaPoseKind.Distance:
                {
                    if (d.part == "ring")
                    {
                        if (!OnPlane(ray, cam.transform.forward, f.Origin, out at)) return false;
                        if (probe) return true;
                        float grow = (at - f.Origin).magnitude - (d.grab - f.Origin).magnitude;
                        Put(it, Round(Mathf.Clamp(d.startF + grow / Mathf.Abs(Or1(f.Scale.x)) * Mathf.Sign(Or1(d.startF)), h.Min, h.Max), 0.05f), d.gesture);
                        return true;
                    }
                    var dir = f.Rotation * Vector3.forward;
                    if (!Along(ray, f.Origin, dir, out at)) return false;
                    if (probe) return true;
                    float t = Vector3.Dot(at - f.Origin, dir) - Vector3.Dot(d.grab - f.Origin, dir);
                    Put(it, Round(Mathf.Clamp(d.startF + t / Or1(f.Scale.x), h.Min, h.Max), 0.05f), d.gesture);
                    return true;
                }
                case SaturaPoseKind.Surface:
                {
                    var n = it.normal;
                    SurfAxes(n, out var ta, out var tb);
                    if (d.part == "x" || d.part == "y")
                    {
                        if (!Along(ray, d.startWorld, d.part == "x" ? ta : tb, out at)) return false;
                    }
                    else if (!OnPlane(ray, n, d.startWorld, out at)) return false;
                    if (probe) return true;
                    var want = d.startV + at - d.grab;
                    if (Physics.Raycast(want + n * 0.25f, -n, out var hit, 0.5f, ~(1 << 2), QueryTriggerInteraction.Ignore)) want = hit.point;
                    Put(it, want, d.gesture);
                    return true;
                }
            }
            return false;
        }

        static void WorldInput()
        {
            switch (ev.type)
            {
                case EventType.KeyDown:
                    if (ev.keyCode != KeyCode.Escape || (selId == null && _poseSliderSel == null)) break;
                    Deselect();
                    ev.Use();
                    break;
                case EventType.MouseDown:
                    if (ev.button != 0) break;
                    if (dotHover != null)
                    {
                        var err = PoseSelectKey(board, dotHover.id, false);
                        if (err != null) _poseError = err;
                        PoseRemember();
                        PoseRedraw();
                        ev.Use();
                        break;
                    }
                    if (hover == null)
                    {
                        if (selId == null && _poseSliderSel == null) break;
                        Deselect();
                        ev.Use();
                        break;
                    }
                    bool again = hover.h.Id == selId;
                    selId = hover.h.Id;
                    _poseSliderSel = null;
                    _poseSent.Clear();
                    if (hover.dot)
                    {
                        ev.Use();
                        break;
                    }
                    if (hoverPart == "tag" && hover.zeroes && ZeroRect(hover).Contains(mouse))
                    {
                        var zerr = PoseZero(board, hover.h, PoseNewGesture());
                        if (zerr != null) _poseError = zerr;
                        PoseRedraw();
                        ev.Use();
                        break;
                    }
                    if (hoverPart == "tag" && hover.layered && GlobalRect(hover).Contains(mouse))
                    {
                        var gerr = PoseSetGlobal(board, hover.h, !hover.isGlobal, PoseNewGesture());
                        if (gerr != null) _poseError = gerr;
                        PoseRedraw();
                        ev.Use();
                        break;
                    }
                    bool scrub = hoverPart == "tag" && hover.h.Influence != null;
                    if (hoverPart == "tag" && again && !scrub)
                    {
                        Deselect();
                        ev.Use();
                        break;
                    }
                    if (hoverPart != "tag" || scrub)
                    {
                        var part = hover.parts.FirstOrDefault(p => p.name == hoverPart);
                        drag = new Drag
                        {
                            id = hover.h.Id,
                            part = hoverPart,
                            gesture = PoseNewGesture(),
                            startV = hover.val is Vector3 v ? v : Vector3.zero,
                            startF = scrub ? Pct01(hover.h) : Num(hover.val),
                            startWorld = part != null ? part.at : hover.anchor,
                            axis = part != null && part.ring ? part.axis.normalized : Vector3.up,
                            startRot = hover.h.Kind == SaturaPoseKind.Transform ? hover.h.Target.rotation : Spin(hover.h) ?? Quaternion.identity,
                            wasSelected = again,
                            down = mouse
                        };
                        drag.grab = scrub ? hover.anchor : Solve(true, out var first) ? first : drag.startWorld;
                        GUIUtility.hotControl = ControlId;
                    }
                    ev.Use();
                    break;
                case EventType.MouseDrag:
                    if (drag == null) break;
                    if ((mouse - drag.down).magnitude > 3f) drag.moved = true;
                    if (!drag.moved) { ev.Use(); break; }
                    Solve(false, out _);
                    ev.Use();
                    break;
                case EventType.MouseUp:
                    if (drag == null) break;
                    var done = items.FirstOrDefault(i => i.h.Id == drag.id);
                    bool toggle = drag.wasSelected && !drag.moved;
                    Release();
                    if (toggle)
                    {
                        Deselect();
                        ev.Use();
                        break;
                    }
                    if (done != null)
                    {
                        PoseChanged(done.h, true);
                        PoseShowMotion(board, done.h);
                    }
                    ev.Use();
                    break;
            }
        }
    }
}
