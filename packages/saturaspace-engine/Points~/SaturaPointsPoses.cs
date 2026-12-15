#if UNITY_EDITOR && SATURA_SPACE
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SaturaSpace
{
    public static class SaturaPointsPoses
    {
        public static SaturaPoseHandle IkPoint(this SaturaPoseHandles into, string id, string label, string path, string key, string joint, Func<ISaturaIkRig> rig, bool layered = true)
        {
            ISaturaIkRig Need() => rig() ?? throw new InvalidOperationException("the character is not playing");
            var h = new SaturaPoseHandle { Id = id ?? path, Label = label ?? joint, Kind = SaturaPoseKind.Point, UnitText = "cm", Scale = 100f, AxesText = "xyz", Owners = new UnityEngine.Object[] { SaturaPoints.Active } };
            h.Frame = () =>
            {
                var r = rig();
                if (r == null || !r.Base(key, joint, out var at, out var q, out var s)) return SaturaPoseFrame.World;
                var root = r.Root(key, joint);
                if (root != null) h.Target = root;
                return new SaturaPoseFrame(at, q, s);
            };
            h.Get = () => rig() is ISaturaIkRig r ? r.Shown(path, key, joint) : Vector3.zero;
            h.Set = v => Need().Put(path, key, joint, (Vector3)v);
            h.Copies(() => SaturaPoints.Layers(path), o => SaturaPoints.SetLayers(path, (List<SaturaIkPoint>)o));
            h.Reaches(() => rig() is ISaturaIkRig r ? r.Reached(path, key, joint) : new Vector3(float.NaN, 0f, 0f));
            h.Turns(() => rig() is ISaturaIkRig r ? r.Rotation(path, key, joint) : Quaternion.identity, q => Need().Rotate(path, key, joint, q));
            h.Zeroes(() => SaturaPoints.Store(path, Need().Situation, Vector3.zero, Quaternion.identity));
            if (layered) h.Layers(() => !(rig() is ISaturaIkRig r) || SaturaPoints.IsGlobal(path, r.Situation), on => SaturaPoints.SetGlobal(path, Need().Situation, on));
            h.Weighted(() => rig() is ISaturaIkRig r ? SaturaPoints.Weight(path, r.Situation) : 1f, w => SaturaPoints.SetWeight(path, Need().Situation, w));
            return into.Add(h);
        }

        public static SaturaPoseHandle Spot(this SaturaPoseBoard board, string id, string label, string path, Transform target, Transform space, bool onSurface = true)
        {
            var h = new SaturaPoseHandle
            {
                Id = id ?? path,
                Label = label ?? "",
                Kind = onSurface ? SaturaPoseKind.Surface : SaturaPoseKind.Point,
                UnitText = "cm",
                Scale = 100f,
                AxesText = "xyz",
                Owners = new UnityEngine.Object[] { SaturaPoints.Active },
                Frame = () => onSurface ? SaturaPoseFrame.At(target.position) : SaturaPoseFrame.World,
                Get = () => target.position,
                Set = o =>
                {
                    target.position = (Vector3)o;
                    SaturaPoints.PutSpot(path, space, target.position);
                }
            };
            board.Supports.Add(h);
            return h;
        }
    }
}
#endif
