using System;
using System.Collections.Generic;
using UnityEngine;

namespace NavalSuite.Modules.Builder
{
    /// <summary>半空间：满足 n·p + d &lt;= 0 的点在内部。</summary>
    internal struct HPlane
    {
        /// <summary>平面法线。</summary>
        internal Vector3 N;
        /// <summary>平面常数项。</summary>
        internal float D;

        /// <summary>创建半空间平面。</summary>
        internal HPlane(Vector3 n, float d)
        {
            N = n;
            D = d;
        }

        /// <summary>计算点到平面的有向距离。</summary>
        internal float Eval(Vector3 p)
        {
            return N.x * p.x + N.y * p.y + N.z * p.z + D;
        }

        /// <summary>返回反向平面。</summary>
        internal HPlane Flipped()
        {
            return new HPlane(-N, -D);
        }
    }

    /// <summary>
    /// 凸多面体几何工具：凸差集分解 + 结果映射回游戏原生的 8 顶点船体块。
    ///
    /// 游戏顶点编辑船体（id 701）固定 8 个角点槽位 [A,B,C,D,I,II,III,IV]，
    /// 网格固定 24 顶点 / 12 三角形；顶面 f1 = [A,B,D,C]，底面 f2 = [I,II,IV,III]，
    /// 竖棱 A-I、B-II、D-IV、C-III。三棱柱 / 四面体 / 棱锥都可以用「重复角点」精确表达：
    ///   三棱柱：C=D、III=IV（面 6 退化为零面积）
    ///   四面体：C=D、I=II=III=IV（底面退化为一点）
    ///   四棱锥：I=II=III=IV（底面退化为一点）
    /// </summary>
    internal static class ConvexGeom
    {
        /// <summary>判定平面/顶点重合的容差（米）。</summary>
        internal const float Tol = 0.002f;

        /// <summary>小于这个体积（立方米）的碎片直接丢掉。</summary>
        internal const float MinVolume = 0.0005f;

        /// <summary>裁剪时判定点在内/外的容差（米）。</summary>
        private const float ClipEps = 0.0005f;

        /// <summary>合并同一点的距离容差（米），保证相邻面共用同一顶点、不出缝。</summary>
        private const float MergeEps = 1e-5f;

        /// <summary>角点槽位顺序：A=0,B=1,C=2,D=3,I=4,II=5,III=6,IV=7。</summary>
        private static readonly int[][] Faces =
        {
            new[] { 0, 1, 3, 2 }, // f1 A B D C
            new[] { 4, 5, 7, 6 }, // f2 I II IV III
            new[] { 1, 3, 7, 5 }, // f3 B D IV II
            new[] { 4, 0, 2, 6 }, // f4 I A C III
            new[] { 1, 0, 4, 5 }, // f5 B A I II
            new[] { 2, 3, 7, 6 }, // f6 C D IV III
        };

        /// <summary>与游戏 _cachedTriangles 完全一致的 12 个三角形（槽位索引）。</summary>
        private static readonly int[][] Tris =
        {
            new[] { 0, 1, 2 }, new[] { 2, 1, 3 },
            new[] { 5, 4, 6 }, new[] { 6, 7, 5 },
            new[] { 1, 7, 3 }, new[] { 7, 1, 5 },
            new[] { 4, 0, 6 }, new[] { 6, 0, 2 },
            new[] { 1, 0, 5 }, new[] { 5, 0, 4 },
            new[] { 7, 2, 3 }, new[] { 7, 6, 2 },
        };

        // ------------------------------------------------------------------
        // 体积 / 有向体积
        // ------------------------------------------------------------------

        /// <summary>计算角点块的有向体积。</summary>
        internal static float SignedVolume(Vector3[] c)
        {
            if (c == null || c.Length != 8) return 0f;
            float sum = 0f;
            for (int i = 0; i < Tris.Length; i++)
            {
                Vector3 a = c[Tris[i][0]];
                Vector3 b = c[Tris[i][1]];
                Vector3 d = c[Tris[i][2]];
                sum += Vector3.Dot(a, Vector3.Cross(b, d));
            }
            return sum / 6f;
        }

        /// <summary>计算角点块的体积。</summary>
        internal static float Volume(Vector3[] c)
        {
            return Mathf.Abs(SignedVolume(c));
        }

        // ------------------------------------------------------------------
        // 角点 -> 半空间 / 顶点 / 面
        // ------------------------------------------------------------------

        /// <summary>由 8 个角点生成 6 个半空间平面。</summary>
        internal static List<HPlane> PlanesFromCorners(Vector3[] c)
        {
            var planes = new List<HPlane>(6);
            if (c == null || c.Length != 8) return planes;
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < 8; i++) centroid += c[i];
            centroid /= 8f;

            for (int f = 0; f < Faces.Length; f++)
            {
                int[] idx = Faces[f];
                Vector3 p0 = c[idx[0]];
                Vector3 p1 = c[idx[1]];
                Vector3 p2 = c[idx[2]];
                Vector3 p3 = c[idx[3]];
                if (!AddFacePlane(planes, p0, p1, p2, p3, centroid)) continue;
            }
            return planes;
        }

        private static bool AddFacePlane(List<HPlane> planes, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 centroid)
        {
            Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
            if (n.sqrMagnitude < 1e-10f)
            {
                n = Vector3.Cross(p2 - p0, p3 - p0);
            }
            if (n.sqrMagnitude < 1e-10f) return false;
            n.Normalize();
            if (Vector3.Dot(n, centroid - p0) > 0f) n = -n;
            float d = -Vector3.Dot(n, p0);
            for (int i = 0; i < planes.Count; i++)
            {
                if (Vector3.Dot(planes[i].N, n) > 0.9999f && Mathf.Abs(planes[i].D - d) < Tol * 4f) return false;
            }
            planes.Add(new HPlane(n, d));
            return true;
        }

        /// <summary>按容差去重后添加顶点。</summary>
        internal static bool AddUnique(List<Vector3> list, Vector3 p)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if ((list[i] - p).sqrMagnitude <= Tol * Tol) return false;
            }
            list.Add(p);
            return true;
        }

        /// <summary>三个平面的交点；平行/退化返回 false。</summary>
        private static bool Intersect3(HPlane a, HPlane b, HPlane c, out Vector3 p)
        {
            p = Vector3.zero;
            Vector3 bc = Vector3.Cross(b.N, c.N);
            float det = Vector3.Dot(a.N, bc);
            if (Mathf.Abs(det) < 1e-8f) return false;
            Vector3 ca = Vector3.Cross(c.N, a.N);
            Vector3 ab = Vector3.Cross(a.N, b.N);
            p = ((-a.D) * bc + (-b.D) * ca + (-c.D) * ab) / det;
            return true;
        }

        /// <summary>求半空间集合的交点，即凸体顶点。</summary>
        internal static List<Vector3> VerticesOf(List<HPlane> planes)
        {
            var list = new List<Vector3>(16);
            int n = planes.Count;
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    for (int k = j + 1; k < n; k++)
                    {
                        Vector3 p;
                        if (!Intersect3(planes[i], planes[j], planes[k], out p)) continue;
                        bool inside = true;
                        for (int q = 0; q < n; q++)
                        {
                            if (planes[q].Eval(p) > Tol * 4f)
                            {
                                inside = false;
                                break;
                            }
                        }
                        if (!inside) continue;
                        AddUnique(list, p);
                    }
                }
            }
            return list;
        }

        /// <summary>把落在每个平面上的顶点按环绕排序，得到多边形面。</summary>
        internal static List<List<int>> FacesOf(List<Vector3> verts, List<HPlane> planes)
        {
            var faces = new List<List<int>>();
            for (int p = 0; p < planes.Count; p++)
            {
                var idx = new List<int>();
                for (int i = 0; i < verts.Count; i++)
                {
                    if (Mathf.Abs(planes[p].Eval(verts[i])) <= Tol * 4f) idx.Add(i);
                }
                if (idx.Count < 3) continue;
                var ordered = OrderAroundNormal(verts, idx, planes[p].N);
                if (ordered.Count >= 3) faces.Add(ordered);
            }
            return faces;
        }

        private static List<int> OrderAroundNormal(List<Vector3> verts, List<int> idx, Vector3 normal)
        {
            Vector3 center = Vector3.zero;
            for (int i = 0; i < idx.Count; i++) center += verts[idx[i]];
            center /= idx.Count;

            Vector3 u = verts[idx[1]] - verts[idx[0]];
            u -= normal * Vector3.Dot(u, normal);
            if (u.sqrMagnitude < 1e-10f)
            {
                u = Vector3.Cross(normal, Vector3.right);
                if (u.sqrMagnitude < 1e-10f) u = Vector3.Cross(normal, Vector3.up);
            }
            u.Normalize();
            Vector3 v = Vector3.Cross(normal, u);

            var sorted = new List<int>(idx);
            var angles = new float[sorted.Count];
            for (int i = 0; i < sorted.Count; i++)
            {
                Vector3 d = verts[sorted[i]] - center;
                angles[i] = Mathf.Atan2(Vector3.Dot(d, v), Vector3.Dot(d, u));
            }
            for (int i = 0; i < sorted.Count - 1; i++)
            {
                for (int j = 0; j < sorted.Count - 1 - i; j++)
                {
                    if (angles[j] > angles[j + 1])
                    {
                        float ta = angles[j]; angles[j] = angles[j + 1]; angles[j + 1] = ta;
                        int ti = sorted[j]; sorted[j] = sorted[j + 1]; sorted[j + 1] = ti;
                    }
                }
            }
            // 去掉重复顶点
            var result = new List<int>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                if (!result.Contains(sorted[i])) result.Add(sorted[i]);
            }
            return result;
        }

        // ------------------------------------------------------------------
        // 顶点/面 -> 8 角点块
        // ------------------------------------------------------------------

        /// <summary>把顶点与面映射成 8 角点块。</summary>
        internal static bool MapToBlock(List<Vector3> v, List<List<int>> faces, out Vector3[] corners)
        {
            corners = null;
            if (v == null || faces == null) return false;

            var fs = new List<List<int>>();
            for (int i = 0; i < faces.Count; i++)
            {
                if (faces[i] != null && faces[i].Count >= 3) fs.Add(faces[i]);
            }

            if (v.Count == 8) return MapHexa(v, fs, out corners);
            if (v.Count == 6) return MapPrism(v, fs, out corners);
            if (v.Count == 5) return MapPyramid(v, fs, out corners);
            if (v.Count == 4) return MapTetra(v, fs, out corners);
            return false;
        }

        private static bool AllQuads(List<List<int>> fs)
        {
            for (int i = 0; i < fs.Count; i++)
            {
                if (fs[i].Count != 4) return false;
            }
            return true;
        }

        private static bool MapHexa(List<Vector3> v, List<List<int>> fs, out Vector3[] corners)
        {
            corners = null;
            if (fs.Count != 6 || !AllQuads(fs)) return false;

            for (int fi = 0; fi < fs.Count; fi++)
            {
                int[] top = fs[fi].ToArray();
                // 找与 top 完全不共享顶点的对面
                int[] bottomFace = null;
                for (int fj = 0; fj < fs.Count; fj++)
                {
                    if (fj == fi) continue;
                    bool share = false;
                    for (int i = 0; i < fs[fj].Count; i++)
                    {
                        if (fs[fi].Contains(fs[fj][i])) { share = true; break; }
                    }
                    if (!share) { bottomFace = fs[fj].ToArray(); break; }
                }
                if (bottomFace == null) continue;

                // 每个顶面顶点在「不属于顶面」的相邻顶点里应只有 1 个（竖棱）
                int[] q = new int[4];
                bool ok = true;
                for (int i = 0; i < 4 && ok; i++)
                {
                    var cands = new HashSet<int>();
                    for (int fj = 0; fj < fs.Count; fj++)
                    {
                        if (fj == fi) continue;
                        List<int> f = fs[fj];
                        int pos = f.IndexOf(top[i]);
                        if (pos < 0) continue;
                        int n = f.Count;
                        int prev = f[(pos + n - 1) % n];
                        int next = f[(pos + 1) % n];
                        if (prev != top[i] && !fs[fi].Contains(prev) && bottomFaceContains(bottomFace, prev)) cands.Add(prev);
                        if (next != top[i] && !fs[fi].Contains(next) && bottomFaceContains(bottomFace, next)) cands.Add(next);
                    }
                    if (cands.Count != 1) { ok = false; break; }
                    foreach (int cnd in cands) q[i] = cnd;
                }
                if (!ok) continue;
                if (q[0] == q[1] || q[0] == q[2] || q[0] == q[3] || q[1] == q[2] || q[1] == q[3] || q[2] == q[3]) continue;

                // 候选 1：A=top0,B=top1,D=top2,C=top3；竖棱 A-I,B-II,D-IV,C-III
                if (TryHexaCandidate(v, top, q, false, out corners)) return true;
                // 候选 2：镜像（顶面/底面同时反向）
                if (TryHexaCandidate(v, top, q, true, out corners)) return true;
            }
            return false;
        }

        private static bool bottomFaceContains(int[] face, int idx)
        {
            for (int i = 0; i < face.Length; i++) if (face[i] == idx) return true;
            return false;
        }

        private static bool TryHexaCandidate(List<Vector3> v, int[] top, int[] q, bool mirror, out Vector3[] corners)
        {
            corners = new Vector3[8];
            int a, b, c, d;
            if (!mirror)
            {
                a = top[0]; b = top[1]; d = top[2]; c = top[3];
                corners[0] = v[a];
                corners[1] = v[b];
                corners[2] = v[c];
                corners[3] = v[d];
                corners[4] = v[q[0]]; // I
                corners[5] = v[q[1]]; // II
                corners[7] = v[q[2]]; // IV
                corners[6] = v[q[3]]; // III
            }
            else
            {
                a = top[0]; b = top[3]; d = top[2]; c = top[1];
                corners[0] = v[a];
                corners[1] = v[b];
                corners[2] = v[c];
                corners[3] = v[d];
                corners[4] = v[q[0]]; // I
                corners[5] = v[q[3]]; // II
                corners[7] = v[q[2]]; // IV
                corners[6] = v[q[1]]; // III
            }
            if (SignedVolume(corners) <= 0f) return false;
            return true;
        }

        private static bool MapPrism(List<Vector3> v, List<List<int>> fs, out Vector3[] corners)
        {
            corners = null;
            var tri = new List<int[]>();
            for (int i = 0; i < fs.Count; i++)
            {
                if (fs[i].Count == 3) tri.Add(fs[i].ToArray());
            }
            if (tri.Count != 2) return false;

            int[] t = tri[0];
            if (TryPrism(v, fs, t[0], t[1], t[2], out corners)) return true;
            return TryPrism(v, fs, t[0], t[2], t[1], out corners);
        }

        private static bool TryPrism(List<Vector3> v, List<List<int>> fs, int t0, int t1, int t2, out Vector3[] corners)
        {
            corners = null;
            int[] tops = { t0, t1, t2 };
            int[] b = { -1, -1, -1 };
            for (int i = 0; i < 3; i++)
            {
                int a0 = tops[i];
                int a1 = tops[(i + 1) % 3];
                List<int> shared = null;
                for (int fi = 0; fi < fs.Count; fi++)
                {
                    var f = fs[fi];
                    if (f.Count != 4) continue;
                    if (!f.Contains(a0) || !f.Contains(a1)) continue;
                    shared = f;
                    break;
                }
                if (shared == null) return false;

                int p0 = shared.IndexOf(a0);
                int n = shared.Count;
                int nextOfA0 = shared[(p0 + 1) % n];
                int prevOfA0 = shared[(p0 + n - 1) % n];
                int candA = -1;
                if (!IsTop(nextOfA0, tops)) candA = nextOfA0;
                else if (!IsTop(prevOfA0, tops)) candA = prevOfA0;
                if (candA < 0) return false;

                int p1 = shared.IndexOf(a1);
                int nextOfA1 = shared[(p1 + 1) % n];
                int prevOfA1 = shared[(p1 + n - 1) % n];
                int candB = -1;
                if (!IsTop(nextOfA1, tops)) candB = nextOfA1;
                else if (!IsTop(prevOfA1, tops)) candB = prevOfA1;
                if (candB < 0 || candA == candB) return false;

                if (b[i] >= 0 && b[i] != candA) return false;
                int j = (i + 1) % 3;
                if (b[j] >= 0 && b[j] != candB) return false;
                b[i] = candA;
                b[j] = candB;
            }
            if (b[0] < 0 || b[1] < 0 || b[2] < 0) return false;
            if (b[0] == b[1] || b[0] == b[2] || b[1] == b[2]) return false;

            var cand = new Vector3[8];
            cand[0] = v[t0];
            cand[1] = v[t1];
            cand[3] = v[t2]; // D = t2
            cand[2] = v[t2]; // C = D
            cand[4] = v[b[0]]; // I
            cand[5] = v[b[1]]; // II
            cand[7] = v[b[2]]; // IV
            cand[6] = v[b[2]]; // III = IV
            if (SignedVolume(cand) <= 0f) return false;
            corners = cand;
            return true;
        }

        private static bool IsTop(int index, int[] tops)
        {
            for (int i = 0; i < tops.Length; i++) if (tops[i] == index) return true;
            return false;
        }
        private static bool MapPyramid(List<Vector3> v, List<List<int>> fs, out Vector3[] corners)
        {
            corners = null;
            int[] quad = null;
            for (int i = 0; i < fs.Count; i++)
            {
                if (fs[i].Count == 4) { quad = fs[i].ToArray(); break; }
            }
            if (quad == null) return false;
            int apex = -1;
            for (int i = 0; i < v.Count; i++)
            {
                bool inQuad = false;
                for (int k = 0; k < 4; k++) if (quad[k] == i) { inQuad = true; break; }
                if (!inQuad) { apex = i; break; }
            }
            if (apex < 0) return false;

            if (TryPyramidOrder(v, quad, apex, false, out corners)) return true;
            return TryPyramidOrder(v, quad, apex, true, out corners);
        }

        private static bool TryPyramidOrder(List<Vector3> v, int[] quad, int apex, bool mirror, out Vector3[] corners)
        {
            corners = new Vector3[8];
            int a = quad[0];
            int b = mirror ? quad[3] : quad[1];
            int d = quad[2];
            int c = mirror ? quad[1] : quad[3];
            corners[0] = v[a];
            corners[1] = v[b];
            corners[2] = v[c];
            corners[3] = v[d];
            corners[4] = v[apex];
            corners[5] = v[apex];
            corners[6] = v[apex];
            corners[7] = v[apex];
            return SignedVolume(corners) > 0f;
        }

        private static bool MapTetra(List<Vector3> v, List<List<int>> fs, out Vector3[] corners)
        {
            corners = null;
            if (fs.Count != 4) return false;
            int[] t = fs[0].ToArray();
            if (t.Length != 3) return false;
            int apex = -1;
            for (int i = 0; i < v.Count; i++)
            {
                if (i != t[0] && i != t[1] && i != t[2]) { apex = i; break; }
            }
            if (apex < 0) return false;
            if (TryTetraOrder(v, t[0], t[1], t[2], apex, out corners)) return true;
            return TryTetraOrder(v, t[0], t[2], t[1], apex, out corners);
        }

        private static bool TryTetraOrder(List<Vector3> v, int t0, int t1, int t2, int apex, out Vector3[] corners)
        {
            corners = new Vector3[8];
            corners[0] = v[t0];
            corners[1] = v[t1];
            corners[3] = v[t2];
            corners[2] = v[t2];
            corners[4] = v[apex];
            corners[5] = v[apex];
            corners[6] = v[apex];
            corners[7] = v[apex];
            return SignedVolume(corners) > 0f;
        }

        // ------------------------------------------------------------------
        // 分解
        // ------------------------------------------------------------------

        /// <summary>把网格分解成一个或多个角点块。</summary>
        internal static List<Vector3[]> Decompose(List<Vector3> verts, List<List<int>> faces)
        {
            var result = new List<Vector3[]>();
            Vector3[] single;
            if (MapToBlock(verts, faces, out single) && Volume(single) > MinVolume)
            {
                result.Add(single);
                return result;
            }
            return Tetrahedralize(verts, faces);
        }

        private static List<Vector3[]> Tetrahedralize(List<Vector3> v, List<List<int>> faces)
        {
            var result = new List<Vector3[]>();
            if (v.Count < 4) return result;
            int apex = 0;
            for (int fi = 0; fi < faces.Count; fi++)
            {
                var f = faces[fi];
                if (f.Contains(apex)) continue;
                for (int i = 1; i + 1 < f.Count; i++)
                {
                    int i0 = f[0];
                    int i1 = f[i];
                    int i2 = f[i + 1];
                    if (i0 == apex || i1 == apex || i2 == apex) continue;
                    Vector3[] tetra;
                    if (!TryTetraOrder(v, i0, i1, i2, apex, out tetra))
                    {
                        // 面的环保留方向不确定，换一个绕向再试
                        if (!TryTetraOrder(v, i0, i2, i1, apex, out tetra)) continue;
                    }
                    if (Volume(tetra) <= MinVolume) continue;
                    result.Add(tetra);
                }
            }
            return result;
        }

        // ------------------------------------------------------------------
        // 减法入口
        // ------------------------------------------------------------------

        /// <summary>
        /// 计算 A - B（两个 8 角点凸块），返回补集分解出的原生块们。
        /// removedWhole = true 表示 A 完全在 B 内部（应整体删除）。
        ///
        /// 实现是「按点裁剪凸多面体」：从 A 的 8 个原始角点 + 6 个原始面出发，
        /// 依次用 B 的每个面裁剪。原始角点永远是同一份坐标（不重新用平面求交），
        /// 新产生的点只来自「原边 × 切割面」，同一条边只算一次并被相邻面共用。
        /// 这样没被切到的面、边、角点坐标与切割前完全一致，不会因浮点/拟合平面产生偏移。
        /// </summary>
        internal static List<Vector3[]> SubtractBlocks(Vector3[] a, Vector3[] b, out bool removedWhole)
        {
            removedWhole = false;
            var res = new List<Vector3[]>();
            if (a == null || b == null || a.Length != 8 || b.Length != 8) return res;

            var pb = PlanesFromCorners(b);
            if (pb.Count < 4) return res;

            // AABB 快速排除（不相交时原样返回一块，调用方据此跳过）
            if (!AabbOverlap(a, b))
            {
                res.Add(a);
                return res;
            }

            Poly cur = PolyOf(a);
            bool cutAny = false;
            for (int i = 0; i < pb.Count; i++)
            {
                HPlane plane = pb[i];
                int inside = 0, outside = 0;
                for (int k = 0; k < cur.V.Count; k++)
                {
                    if (plane.Eval(cur.V[k]) <= ClipEps) inside++;
                    else outside++;
                }
                if (outside == 0) continue;      // 这一刀完全切不到外侧，跳过
                if (inside == 0)
                {
                    // A 完全在这一刀的外侧 -> 与 B 不相交（可能被前面的刀切过，但那种情况不可能全在外侧）
                    res.Clear();
                    res.Add(a);
                    return res;
                }

                // 外侧碎块：内部是 plane.Eval <= 0，所以外侧 = 用翻转平面裁剪
                Poly outsidePoly = Clip(cur, plane.Flipped());
                if (outsidePoly.V.Count >= 4 && outsidePoly.F.Count >= 4)
                {
                    cutAny = true;
                    List<Vector3[]> blocks = Decompose(outsidePoly.V, outsidePoly.F);
                    for (int k = 0; k < blocks.Count; k++)
                    {
                        if (Volume(blocks[k]) > MinVolume) res.Add(blocks[k]);
                    }
                }

                Poly insidePoly = Clip(cur, plane);
                if (insidePoly.V.Count < 4 || insidePoly.F.Count < 4) break; // 保守终止
                cur = insidePoly;
            }

            removedWhole = !cutAny;   // 一刀都没切到外侧 = A 完全在 B 里
            if (removedWhole) res.Clear();
            return res;
        }

        private static bool AabbOverlap(Vector3[] a, Vector3[] b)
        {
            Vector3 amin = a[0], amax = a[0], bmin = b[0], bmax = b[0];
            for (int i = 1; i < 8; i++)
            {
                amin = MinV(amin, a[i]); amax = MaxV(amax, a[i]);
                bmin = MinV(bmin, b[i]); bmax = MaxV(bmax, b[i]);
            }
            if (amax.x < bmin.x - ClipEps || bmax.x < amin.x - ClipEps) return false;
            if (amax.y < bmin.y - ClipEps || bmax.y < amin.y - ClipEps) return false;
            if (amax.z < bmin.z - ClipEps || bmax.z < amin.z - ClipEps) return false;
            return true;
        }

        private static Vector3 MinV(Vector3 a, Vector3 b)
        {
            return new Vector3(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Min(a.z, b.z));
        }

        private static Vector3 MaxV(Vector3 a, Vector3 b)
        {
            return new Vector3(Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y), Mathf.Max(a.z, b.z));
        }

        // ------------------------------------------------------------------
        // 凸多面体裁剪（顶点 + 面的拓扑，原顶点原样保留）
        // ------------------------------------------------------------------

        private sealed class Poly
        {
            /// <summary>多边形顶点。</summary>
            internal List<Vector3> V;
            /// <summary>多边形的面索引。</summary>
            internal List<List<int>> F;
        }

        private static Poly PolyOf(Vector3[] c)
        {
            var p = new Poly
            {
                V = new List<Vector3>(8),
                F = new List<List<int>>(6)
            };
            for (int i = 0; i < 8; i++) p.V.Add(c[i]);
            for (int f = 0; f < Faces.Length; f++)
            {
                int[] s = Faces[f];
                // 去掉重复坐标造成的退化面（三棱柱/四面体会出现），保留多边形环
                var face = new List<int>(4);
                for (int k = 0; k < 4; k++)
                {
                    bool dup = false;
                    for (int q = 0; q < face.Count; q++)
                    {
                        if ((p.V[face[q]] - p.V[s[k]]).sqrMagnitude <= MergeEps * MergeEps) { dup = true; break; }
                    }
                    if (!dup) face.Add(s[k]);
                }
                if (face.Count >= 3) p.F.Add(face);
            }
            return p;
        }

        /// <summary>用半空间（Eval &lt;= 0 一侧为内）裁剪多面体，返回保留部分。</summary>
        private static Poly Clip(Poly poly, HPlane plane)
        {
            var result = new Poly
            {
                V = new List<Vector3>(poly.V.Count + 8),
                F = new List<List<int>>(poly.F.Count + 1)
            };
            int n = poly.V.Count;
            var vmap = new int[n];
            for (int i = 0; i < n; i++) vmap[i] = -1;

            var edgeCache = new Dictionary<long, int>();
            var cutVerts = new List<int>();

            for (int fi = 0; fi < poly.F.Count; fi++)
            {
                List<int> f = poly.F[fi];
                int fn = f.Count;
                var nf = new List<int>(fn + 2);
                for (int k = 0; k < fn; k++)
                {
                    int i = f[k];
                    int j = f[(k + 1) % fn];
                    float ei = plane.Eval(poly.V[i]);
                    float ej = plane.Eval(poly.V[j]);
                    bool ini = ei <= ClipEps;
                    bool inj = ej <= ClipEps;

                    if (ini) AddUniqueIndex(nf, MapVertex(result, poly, vmap, i));

                    if (ini != inj)
                    {
                        long key = i < j ? ((long)i << 32) | (uint)j : ((long)j << 32) | (uint)i;
                        int idx;
                        if (!edgeCache.TryGetValue(key, out idx))
                        {
                            float t = ei / (ei - ej);
                            Vector3 x = poly.V[i] + (poly.V[j] - poly.V[i]) * t;
                            idx = AddPoint(result, x);
                            edgeCache[key] = idx;
                            cutVerts.Add(idx);
                        }
                        AddUniqueIndex(nf, idx);
                    }
                }
                TrimConsecutive(nf);
                if (nf.Count >= 3) result.F.Add(nf);
            }

            if (cutVerts.Count >= 3)
            {
                // 切割面的外法线 = 保留侧内部法线的反向；此处内部是 plane.Eval <= 0，外法线 = +plane.N
                List<int> cutFace = OrderAroundNormal(result.V, cutVerts, plane.N);
                if (cutFace.Count >= 3) result.F.Add(cutFace);
            }
            return result;
        }

        private static int MapVertex(Poly result, Poly src, int[] vmap, int i)
        {
            if (vmap[i] >= 0) return vmap[i];
            int idx = AddPoint(result, src.V[i]);
            vmap[i] = idx;
            return idx;
        }

        private static int AddPoint(Poly p, Vector3 x)
        {
            float eps2 = MergeEps * MergeEps;
            for (int i = 0; i < p.V.Count; i++)
            {
                if ((p.V[i] - x).sqrMagnitude <= eps2) return i;
            }
            p.V.Add(x);
            return p.V.Count - 1;
        }

        private static void AddUniqueIndex(List<int> list, int idx)
        {
            if (list.Count > 0 && list[list.Count - 1] == idx) return;
            list.Add(idx);
        }

        private static void TrimConsecutive(List<int> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                if (list[i] == list[i - 1]) list.RemoveAt(i);
            }
            if (list.Count > 1 && list[0] == list[list.Count - 1]) list.RemoveAt(list.Count - 1);
        }
    }
}
