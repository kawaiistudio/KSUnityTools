#if UNITY_2022_1_OR_NEWER
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// How real fabric bunches when a hand drags it down a leg by its hem: a cloth simulation made once in Blender (a knitted
    /// tube, with friction on the skin and on itself), for a thin, a soft and a thick fabric. For each distance pulled and each
    /// direction round the leg it holds the line one sees, from the hem down to where the fabric has not moved. A fold is a
    /// fold on any limb: only its size follows the limb's.
    /// </summary>
    internal sealed class KSSlideCloth
    {
        /// <summary>The thickness of the simulated leg, metres.</summary>
        internal const float Radius = 0.048f;

        private int _states, _rows, _columns;
        private float _hem;
        private float[] _pulled, _bunch;                // per state; [0] is the fabric at rest
        private Vector2[] _line;                        // state, row, column: down from the hem, out from the skin

        internal float Most => _pulled[_states - 1];
        internal float Hem => _hem;

        private static readonly Dictionary<string, KSSlideCloth> Loaded = new Dictionary<string, KSSlideCloth>();

        internal static KSSlideCloth For(KSTouchFolds.Fabric fabric)
        {
            string name = fabric == KSTouchFolds.Fabric.Leather ? "thick" : fabric == KSTouchFolds.Fabric.Tights || fabric == KSTouchFolds.Fabric.Latex ? "thin" : "cotton";
            if (Loaded.TryGetValue(name, out var cloth)) return cloth;
            string path = KawaiiStudioPaths.ToAbsolute(KawaiiStudioPaths.PackageRoot + "/Editor/Tools/VRC/Clothes Slide/Cloth/" + name + ".bytes");
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (new string(r.ReadChars(4)) != "KSCL" || r.ReadInt32() != 2) throw new InvalidDataException(path);
                var c = new KSSlideCloth { _states = r.ReadInt32() + 1, _rows = r.ReadInt32(), _columns = r.ReadInt32(), _hem = r.ReadSingle() };
                r.ReadSingle();
                float[] Row() { var v = new float[c._states]; for (int i = 1; i < v.Length; i++) v[i] = r.ReadSingle(); return v; }
                c._pulled = Row(); Row(); c._bunch = Row();
                int one = c._rows * c._columns;
                c._line = new Vector2[c._states * one];
                for (int i = one; i < c._line.Length; i++) c._line[i] = new Vector2(Mathf.HalfToFloat(r.ReadUInt16()), Mathf.HalfToFloat(r.ReadUInt16()));
                return Loaded[name] = c;
            }
        }

        private int State(float pulled, out float t)
        {
            int k = 0;
            while (k < _states - 2 && _pulled[k + 1] < pulled) k++;
            t = Mathf.Clamp01((pulled - _pulled[k]) / Mathf.Max(_pulled[k + 1] - _pulled[k], 1e-6f));
            return k;
        }

        /// <summary>How long the bunch is, under the hem.</summary>
        internal float Bunch(float pulled) { int k = State(pulled, out float t); return Mathf.Lerp(_bunch[k], _bunch[k + 1], t); }

        /// <param name="part">Where in the bunched fabric, 0 under the hem, 1 where it has not moved.</param>
        /// <returns>x: how far down the bunch, 0..1 of its length; y: how far out, metres.</returns>
        internal Vector2 At(float pulled, float part, float angle)
        {
            int k = State(pulled, out float t);
            float row = Mathf.Clamp(part, 0f, 1f) * (_rows - 1.001f), column = Mathf.Repeat(angle / (2f * Mathf.PI), 1f) * _columns;
            int j = (int)row, i = (int)column % _columns, i1 = (i + 1) % _columns; float fj = row - j, fi = column - (int)column;
            Vector2 Of(int state)
            {
                if (state == 0) return new Vector2(Mathf.Clamp01(part), 0f);
                int at = (state * _rows + j) * _columns;
                var v = Vector2.Lerp(Vector2.Lerp(_line[at + i], _line[at + i1], fi), Vector2.Lerp(_line[at + _columns + i], _line[at + _columns + i1], fi), fj);
                return new Vector2(v.x / Mathf.Max(_bunch[state], 1e-5f), v.y);
            }
            return Vector2.Lerp(Of(k), Of(k + 1), t);
        }
    }

    /// <summary>One garment on one limb, pulled by a given distance: where each point of its fabric goes.</summary>
    internal sealed class KSSlidePull
    {
        private readonly KSSlideCloth _cloth;
        private readonly float _pulled, _state, _scale, _hem, _fabric;

        /// <summary>How long the hem and the bunch under it are along the limb.</summary>
        internal readonly float Length;

        /// <param name="scale">The limb's thickness against the simulated leg's.</param>
        /// <param name="pulled">How far the edge is pulled, metres.</param>
        internal KSSlidePull(KSSlideCloth cloth, float scale, float pulled)
        {
            _cloth = cloth; _scale = scale; _pulled = pulled;
            _state = Mathf.Min(pulled / scale, cloth.Most);
            _hem = cloth.Hem * scale;
            // pulled further than the simulation went, the bunch keeps its folds, with more fabric in each
            Length = _hem + cloth.Bunch(_state) * scale;
            // all the fabric down to the foot of the bunch is in it, and what is below has not moved
            _fabric = pulled + Length;
        }

        /// <param name="fromEdge">Along the fabric, metres.</param>
        /// <param name="length">Of the fabric, down to where it holds on.</param>
        /// <param name="free">Nothing holds it there: once that length is in the bunch, what is below is pushed along as it is.</param>
        /// <returns>x: along the limb from where the edge was, y: how much further out.</returns>
        internal Vector2 At(float fromEdge, float length, float angle, bool free = false)
        {
            if (_pulled <= 0f) return new Vector2(fromEdge, 0f);
            float hem = Mathf.Min(_hem, length * 0.3f), fabric = Mathf.Min(_fabric, length);
            float bottom = free ? _pulled + Length : Mathf.Min(_pulled + Length, fabric);
            if (fromEdge >= fabric) return new Vector2(fromEdge + (free ? bottom - fabric : 0f), 0f);
            float top = Mathf.Min(_pulled + hem, bottom);
            // the hem follows the folds it stands on: a hand never pulls it quite straight. The elastic of a wide sleeve stays round
            float edge = _cloth.At(_state, 0f, angle).x;
            if (fromEdge <= hem) return new Vector2(_pulled + fromEdge + (free ? 0f : edge * (bottom - top)), 0f);
            var v = _cloth.At(_state, (fromEdge - hem) / Mathf.Max(fabric - hem, 1e-5f), angle);
            if (free) v.x = Mathf.Max(v.x - edge * Mathf.Clamp01(1f - (fromEdge - hem) / Mathf.Max((fabric - hem) * 0.15f, 1e-5f)), 0f);
            return new Vector2(Mathf.LerpUnclamped(top, bottom, v.x), v.y * _scale);
        }

        /// <summary>How far out the folds are at a place along the limb.</summary>
        internal float Out(float along, float length, float angle, bool free = false)
        {
            float fabric = Mathf.Min(_fabric, length), bottom = free ? _pulled + Length : Mathf.Min(_pulled + Length, fabric);
            if (_pulled <= 0f || along <= _pulled || along >= bottom) return 0f;
            float lo = _pulled, hi = fabric - 1e-5f; Vector2 v = Vector2.zero;
            lo = Mathf.Min(_hem, length * 0.3f);
            for (int i = 0; i < 12; i++) { float mid = (lo + hi) * 0.5f; v = At(mid, length, angle, free); if (v.x < along) lo = mid; else hi = mid; }
            return v.y;
        }
    }
}
#endif
