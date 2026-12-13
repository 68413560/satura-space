using System;
using System.Collections.Generic;
using UnityEngine;

namespace SaturaSpace
{
    [Serializable]
    public class SaturaIkPoint
    {
        [Tooltip("The action, its key pose and the joint, like pickTps/swing/handR")] public string at;
        [Tooltip("Empty: in every situation. Otherwise only in this one, over the global point")] public string where = "";
        [Tooltip("Where the joint goes on that key pose: the move from where the animation puts it, metres")] public Vector3 move;
        [Tooltip("How the joint is turned on that key pose, from how the animation turns it")] public Quaternion turn = Quaternion.identity;
        [Tooltip("The share of the way the joint goes")] [Range(0, 1)] public float weight = 1;
    }

    [Serializable]
    public class SaturaSpot
    {
        [Tooltip("The staging, its situation and the point, like PickTps/Wall/target")] public string at;
        [Tooltip("Where the point sits, in the space of what owns it, metres")] public Vector3 local;
    }

    public interface ISaturaIkRig
    {
        string Situation { get; }
        bool Base(string key, string joint, out Vector3 at, out Quaternion rotation, out Vector3 scale);
        Vector3 Shown(string path, string key, string joint);
        void Put(string path, string key, string joint, Vector3 move);
        Vector3 Reached(string path, string key, string joint);
        Quaternion Rotation(string path, string key, string joint);
        void Rotate(string path, string key, string joint, Quaternion world);
        Transform Root(string key, string joint);
    }

    public class SaturaPoints : ScriptableObject
    {
        public const string ResourceName = "SaturaPoints";

        [Header("IK points over the key poses")] public List<SaturaIkPoint> ik = new List<SaturaIkPoint>();
        [Header("Support points of the stagings")] public List<SaturaSpot> spots = new List<SaturaSpot>();

        static SaturaPoints active;

        public static SaturaPoints Active
        {
            get
            {
                if (active) return active;
                active = Resources.Load<SaturaPoints>(ResourceName);
#if UNITY_EDITOR
                if (!active)
                {
                    if (!UnityEditor.AssetDatabase.IsValidFolder("Assets/Resources")) UnityEditor.AssetDatabase.CreateFolder("Assets", "Resources");
                    active = CreateInstance<SaturaPoints>();
                    UnityEditor.AssetDatabase.CreateAsset(active, "Assets/Resources/" + ResourceName + ".asset");
                }
#endif
                if (!active) active = CreateInstance<SaturaPoints>();
                return active;
            }
        }

        public static string Path(string act, string key, string joint) => act + "/" + key + "/" + joint;

        static Quaternion Q(Quaternion q) => q.x == 0 && q.y == 0 && q.z == 0 && q.w == 0 ? Quaternion.identity : q.normalized;
        static bool Still(Quaternion q) => Quaternion.Angle(q, Quaternion.identity) < 0.01f;

        public static SaturaIkPoint Find(string path, string where = "")
        {
            foreach (var p in Active.ik)
                if (p.at == path && (p.where ?? "") == (where ?? "")) return p;
            return null;
        }

        public static bool Has(string prefix)
        {
            foreach (var p in Active.ik) if (p.at != null && p.at.StartsWith(prefix)) return true;
            return false;
        }

        public static SaturaIkPoint Effective(string path, string situation) => (string.IsNullOrEmpty(situation) ? null : Find(path, situation)) ?? Find(path);

        public static Vector3 Move(string path, string situation) => Effective(path, situation)?.move ?? Vector3.zero;

        public static Quaternion Turn(string path, string situation) => Effective(path, situation) is SaturaIkPoint p ? Q(p.turn) : Quaternion.identity;

        public static float Weight(string path, string situation) => Effective(path, situation)?.weight ?? 1;

        public static bool IsGlobal(string path, string situation) => string.IsNullOrEmpty(situation) || Find(path, situation) == null;

        public static void SetGlobal(string path, string situation, bool global)
        {
            if (string.IsNullOrEmpty(situation)) return;
            var own = Find(path, situation);
            if (global)
            {
                if (own != null) Active.ik.Remove(own);
                return;
            }
            if (own != null) return;
            var g = Find(path);
            Active.ik.Add(new SaturaIkPoint { at = path, where = situation, move = g?.move ?? Vector3.zero, turn = g != null ? Q(g.turn) : Quaternion.identity, weight = g?.weight ?? 1 });
        }

        static SaturaIkPoint Edited(string path, string situation)
        {
            var p = Effective(path, situation);
            if (p != null) return p;
            Active.ik.Add(p = new SaturaIkPoint { at = path });
            return p;
        }

        public static void SetWeight(string path, string situation, float weight)
        {
            Edited(path, situation).weight = Mathf.Clamp01(weight);
            Tidy(path, situation);
        }

        public static void Store(string path, string situation, Vector3 move, Quaternion turn)
        {
            var p = Edited(path, situation);
            if (p.weight <= 0) p.weight = 1;
            (p.move, p.turn) = (move, turn.normalized);
            Tidy(path, situation);
        }

        static void Tidy(string path, string situation)
        {
            if (!IsGlobal(path, situation)) return;
            var g = Find(path);
            if (g != null && g.move.sqrMagnitude < 1e-10f && Still(Q(g.turn))) Active.ik.Remove(g);
        }

        public static List<SaturaIkPoint> Layers(string path)
        {
            var list = new List<SaturaIkPoint>();
            foreach (var p in Active.ik) if (p.at == path) list.Add(JsonUtility.FromJson<SaturaIkPoint>(JsonUtility.ToJson(p)));
            return list;
        }

        public static void SetLayers(string path, List<SaturaIkPoint> layers)
        {
            Active.ik.RemoveAll(p => p.at == path);
            foreach (var l in layers)
            {
                var c = JsonUtility.FromJson<SaturaIkPoint>(JsonUtility.ToJson(l));
                c.at = path;
                Active.ik.Add(c);
            }
        }

        public static SaturaSpot FindSpot(string path)
        {
            foreach (var s in Active.spots) if (s.at == path) return s;
            return null;
        }

        public static void PutSpot(string path, Transform space, Vector3 world)
        {
            var s = FindSpot(path);
            if (s == null) Active.spots.Add(s = new SaturaSpot { at = path });
            s.local = space ? space.InverseTransformPoint(world) : world;
        }

        static readonly Dictionary<Transform, Vector3> home = new Dictionary<Transform, Vector3>();
        static readonly HashSet<Transform> placed = new HashSet<Transform>();

        public static void KeepSpot(string path, Transform space, Transform target)
        {
            if (!target) return;
            if (!home.ContainsKey(target)) home[target] = target.localPosition;
            var s = FindSpot(path);
            if (s != null)
            {
                target.position = space ? space.TransformPoint(s.local) : s.local;
                placed.Add(target);
            }
            else if (placed.Remove(target)) target.localPosition = home[target];
        }
    }
}
