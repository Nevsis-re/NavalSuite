using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace NavalSuite.Modules.AirPlus
{
    /// <summary>
    /// MTL 材质定义（从 .mtl 里读出来的一个 newmtl 段）。
    /// </summary>
    internal sealed class MtlDef
    {
        /// <summary>材质名。</summary>
        public string Name;
        /// <summary>漫反射颜色。</summary>
        public Vector3 Kd = Vector3.one;
        /// <summary>高光颜色。</summary>
        public Vector3 Ks = Vector3.zero;
        /// <summary>高光锐度。</summary>
        public float Ns = 10f;
        /// <summary>透明度。</summary>
        public float Alpha = 1f;
        /// <summary>漫反射贴图路径。</summary>
        public string MapKd;
        /// <summary>高光贴图路径。</summary>
        public string MapKs;
        /// <summary>凹凸贴图路径。</summary>
        public string MapBump;
    }

    /// <summary>
    /// OBJ 的一个材质组（按 usemtl 切分）。字段名与任务约定一致。
    /// </summary>
    internal sealed class ObjPart
    {
        /// <summary>子网格使用的材质名。</summary>
        public string Material;
        /// <summary>顶点列表。</summary>
        public List<Vector3> Verts = new List<Vector3>();
        /// <summary>法线列表。</summary>
        public List<Vector3> Normals = new List<Vector3>();
        /// <summary>UV 列表。</summary>
        public List<Vector2> Uvs = new List<Vector2>();
        /// <summary>三角形索引。</summary>
        public List<int> Tris = new List<int>();
        /// <summary>是否带法线。</summary>
        public bool HasNormals = true;
        /// <summary>是否带 UV。</summary>
        public bool HasUvs = true;
    }

    /// <summary>
    /// 一份已解析好的模型资源（合并后的 Mesh + 材质数组），可被多架飞机共享。
    /// 用引用计数管理生命周期：最后一架飞机销毁时释放网格/材质/贴图。
    /// </summary>
    internal sealed class ModelAsset
    {
        /// <summary>模型来源路径。</summary>
        internal string SourcePath;
        /// <summary>模型缓存键。</summary>
        internal string CacheKey;
        /// <summary>合并后的网格。</summary>
        internal Mesh Mesh;
        /// <summary>材质数组。</summary>
        internal Material[] Materials;
        /// <summary>贴图数组。</summary>
        internal Texture2D[] Textures;
        /// <summary>模型包围盒。</summary>
        internal Bounds Bounds;
        /// <summary>引用计数。</summary>
        internal int RefCount;
    }

    /// <summary>
    /// 精简 OBJ/MTL/贴图运行时加载器（航空程序集专用，不依赖 Builder 的 ColoredModel）。
    ///
    /// 职责：
    ///   - 解析 OBJ（v / vn / vt / usemtl / mtllib / f，多边形按扇形三角化）；
    ///   - 解析 MTL（newmtl / Kd / Ks / Ns / d / Tr / map_Kd / map_Ks / map_Bump）；
    ///   - 解析贴图相对路径（兼容反斜杠、大小写、引号）；
    ///   - BuildMaterial：Standard 着色器（回退 Legacy Shaders/Diffuse → Sprites/Default）；
    ///   - Acquire/Release/ResetCache：按 (路径|朝向|时间戳) 缓存 ModelAsset 并引用计数。
    ///
    /// 约定：解析失败只记录 <see cref="LastError"/> 并返回空/ null，绝不抛异常。
    /// </summary>
    internal static class ObjMiniLoader
    {
        /// <summary>日志前缀。</summary>
        internal const string LogTag = "[飞机模型] ";

        /// <summary>单个模型允许的最大顶点数（与任务约定一致：> 200 万直接跳过）。</summary>
        internal const int MaxVertices = 2000000;

        private static readonly Dictionary<string, ModelAsset> Cache =
            new Dictionary<string, ModelAsset>(StringComparer.OrdinalIgnoreCase);

        /// <summary>最近一次失败原因（成功时为 null）。</summary>
        internal static string LastError;

        /// <summary>当前缓存的模型数量（用于面板状态行）。</summary>
        internal static int LoadedCount
        {
            get { return Cache.Count; }
        }

        // ================================================================== 公共 API

        /// <summary>
        /// 读取 OBJ，按 usemtl 分组成若干 <see cref="ObjPart"/>。
        /// 失败（文件不存在 / 解析为空 / 顶点过多）时返回空列表并设置 <see cref="LastError"/>。
        /// </summary>
        internal static List<ObjPart> Load(string objPath)
        {
            LastError = null;
            List<ObjPart> parts = new List<ObjPart>();
            if (string.IsNullOrEmpty(objPath))
            {
                LastError = "OBJ 路径为空";
                return parts;
            }
            if (!File.Exists(objPath))
            {
                LastError = "OBJ 文件不存在：" + objPath;
                return parts;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(objPath);
            }
            catch (Exception ex)
            {
                LastError = "读取 OBJ 失败：" + ex.Message;
                return parts;
            }

            List<Vector3> v = new List<Vector3>();
            List<Vector3> vn = new List<Vector3>();
            List<Vector2> vt = new List<Vector2>();
            Dictionary<string, ObjPart> map =
                new Dictionary<string, ObjPart>(StringComparer.OrdinalIgnoreCase);
            ObjPart cur = null;
            string curName = "";
            char[] sep = new char[] { ' ', '\t' };

            try
            {
                for (int ln = 0; ln < lines.Length; ln++)
                {
                    string line = lines[ln].Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length == 0) continue;

                    switch (p[0])
                    {
                        case "v":
                            if (p.Length >= 4) v.Add(new Vector3(PF(p[1]), PF(p[2]), PF(p[3])));
                            break;
                        case "vn":
                            if (p.Length >= 4) vn.Add(new Vector3(PF(p[1]), PF(p[2]), PF(p[3])));
                            break;
                        case "vt":
                            if (p.Length >= 3) vt.Add(new Vector2(PF(p[1]), PF(p[2])));
                            break;
                        case "usemtl":
                            curName = p.Length >= 2 ? p[1] : "";
                            if (!map.TryGetValue(curName, out cur))
                            {
                                cur = new ObjPart();
                                cur.Material = curName;
                                map[curName] = cur;
                                parts.Add(cur);
                            }
                            break;
                        case "f":
                            if (p.Length < 4) break;
                            if (cur == null)
                            {
                                curName = "";
                                if (!map.TryGetValue(curName, out cur))
                                {
                                    cur = new ObjPart();
                                    cur.Material = curName;
                                    map[curName] = cur;
                                    parts.Add(cur);
                                }
                            }
                            AppendFace(p, v, vn, vt, cur);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                LastError = "解析 OBJ 失败：" + ex.Message;
                return new List<ObjPart>();
            }

            if (v.Count > MaxVertices)
            {
                LastError = "顶点数过多（" + v.Count + " > " + MaxVertices + "）";
                return new List<ObjPart>();
            }

            // 去掉没有任何面的材质组
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                if (parts[i].Verts.Count == 0 || parts[i].Tris.Count == 0) parts.RemoveAt(i);
            }
            if (parts.Count == 0) LastError = "OBJ 里没有可用的面";
            return parts;
        }

        /// <summary>
        /// 解析 MTL 文件；失败返回空字典并设置 <see cref="LastError"/>。
        /// </summary>
        internal static Dictionary<string, MtlDef> LoadMtl(string mtlPath)
        {
            Dictionary<string, MtlDef> mtls =
                new Dictionary<string, MtlDef>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(mtlPath) || !File.Exists(mtlPath))
            {
                LastError = "MTL 文件不存在：" + (mtlPath ?? "(空)");
                return mtls;
            }
            string[] lines;
            try
            {
                lines = File.ReadAllLines(mtlPath);
            }
            catch (Exception ex)
            {
                LastError = "读取 MTL 失败：" + ex.Message;
                return mtls;
            }

            MtlDef cur = null;
            char[] sep = new char[] { ' ', '\t' };
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] p = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                switch (p[0])
                {
                    case "newmtl":
                        cur = new MtlDef();
                        cur.Name = p.Length >= 2 ? p[1] : "";
                        mtls[cur.Name] = cur;
                        break;
                    case "Kd":
                        if (cur != null && p.Length >= 4) cur.Kd = new Vector3(PF(p[1]), PF(p[2]), PF(p[3]));
                        break;
                    case "Ks":
                        if (cur != null && p.Length >= 4) cur.Ks = new Vector3(PF(p[1]), PF(p[2]), PF(p[3]));
                        break;
                    case "Ns":
                        if (cur != null && p.Length >= 2) cur.Ns = PF(p[1]);
                        break;
                    case "d":
                        if (cur != null && p.Length >= 2) cur.Alpha = PF(p[1]);
                        break;
                    case "Tr":
                        if (cur != null && p.Length >= 2) cur.Alpha = 1f - PF(p[1]);
                        break;
                    case "map_Kd":
                        if (cur != null) cur.MapKd = TailName(line, "map_Kd");
                        break;
                    case "map_Ks":
                        if (cur != null) cur.MapKs = TailName(line, "map_Ks");
                        break;
                    case "map_Bump":
                    case "map_bump":
                    case "bump":
                        if (cur != null) cur.MapBump = TailName(line, "map_Bump");
                        break;
                }
            }
            return mtls;
        }

        /// <summary>
        /// 用 MTL 定义创建一个材质（任务约定的入口）。
        /// 贴图会在这里加载；调用方负责在不用时释放返回的 Material/Texture（本类的
        /// ModelAsset 会统一管理，见 Acquire）。
        /// </summary>
        internal static Material BuildMaterial(MtlDef def, string mtlDir)
        {
            return CreateMaterial(def, mtlDir, null, null);
        }

        /// <summary>
        /// 取一个模型资源（引用计数 +1）。同一路径/朝向/时间戳只解析一次。
        /// 失败返回 null 并设置 <see cref="LastError"/>。
        /// </summary>
        internal static ModelAsset Acquire(string objPath, bool blenderAxis, bool flipWinding)
        {
            LastError = null;
            if (string.IsNullOrEmpty(objPath))
            {
                LastError = "模型路径为空";
                return null;
            }

            string full;
            long stamp;
            try
            {
                full = Path.GetFullPath(objPath);
                FileInfo fi = new FileInfo(full);
                if (!fi.Exists)
                {
                    LastError = "模型文件不存在：" + objPath;
                    return null;
                }
                stamp = fi.Length ^ fi.LastWriteTimeUtc.Ticks;
            }
            catch (Exception ex)
            {
                LastError = "模型路径无效：" + ex.Message;
                return null;
            }

            string key = full + "|" + (blenderAxis ? "1" : "0") + "|" + (flipWinding ? "1" : "0")
                         + "|" + stamp.ToString(CultureInfo.InvariantCulture);

            ModelAsset cached;
            if (Cache.TryGetValue(key, out cached) && cached != null && cached.Mesh != null)
            {
                cached.RefCount++;
                return cached;
            }

            // 先把旧的同名缓存清掉（文件被替换过）
            ModelAsset old;
            if (Cache.TryGetValue(key, out old) && old != null)
            {
                if (old.RefCount <= 0) DestroyAsset(old);
                Cache.Remove(key);
            }

            List<ObjPart> parts = Load(full);
            if (parts.Count == 0) return null;

            // MTL 与贴图目录
            string mtlDir = Path.GetDirectoryName(full) ?? ".";
            string mtlPath = FindMtlPath(full, mtlDir);
            Dictionary<string, MtlDef> mtls = null;
            if (!string.IsNullOrEmpty(mtlPath))
            {
                string saveErr = LastError;
                mtls = LoadMtl(mtlPath);
                LastError = saveErr; // MTL 失败不覆盖 OBJ 的成功状态
            }

            ModelAsset asset = BuildAsset(full, key, parts, mtls, mtlDir, blenderAxis, flipWinding);
            if (asset == null) return null;
            Cache[key] = asset;
            asset.RefCount = 1;
            return asset;
        }

        /// <summary>引用计数 -1；归零时销毁网格/材质/贴图并从缓存移除。</summary>
        internal static void Release(ModelAsset asset)
        {
            if (asset == null) return;
            asset.RefCount--;
            if (asset.RefCount > 0) return;
            ModelAsset removed;
            if (asset.CacheKey != null && Cache.TryGetValue(asset.CacheKey, out removed) && ReferenceEquals(removed, asset))
                Cache.Remove(asset.CacheKey);
            DestroyAsset(asset);
        }

        /// <summary>强制销毁所有缓存的模型资源（RefreshAll 时调用；调用前应先清掉所有已应用实例）。</summary>
        internal static void ResetCache()
        {
            foreach (ModelAsset asset in Cache.Values)
            {
                if (asset != null) DestroyAsset(asset);
            }
            Cache.Clear();
        }

        // ================================================================== 构建

        private static ModelAsset BuildAsset(string objPath, string key, List<ObjPart> parts,
            Dictionary<string, MtlDef> mtls, string mtlDir, bool blenderAxis, bool flipWinding)
        {
            int totalVerts = 0;
            int totalTris = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                totalVerts += parts[i].Verts.Count;
                totalTris += parts[i].Tris.Count;
            }
            if (totalVerts == 0 || totalTris == 0)
            {
                LastError = "OBJ 里没有可用的面";
                return null;
            }
            if (totalVerts > MaxVertices)
            {
                LastError = "顶点数过多（" + totalVerts + " > " + MaxVertices + "）";
                return null;
            }

            bool anyNormals = true;
            bool anyUvs = true;
            for (int i = 0; i < parts.Count; i++)
            {
                if (!parts[i].HasNormals) anyNormals = false;
                if (!parts[i].HasUvs) anyUvs = false;
            }

            Mesh mesh = new Mesh();
            mesh.name = "NavalSuiteModel_" + Path.GetFileNameWithoutExtension(objPath);
            if (totalVerts > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            Vector3[] verts = new Vector3[totalVerts];
            Vector3[] normals = anyNormals ? new Vector3[totalVerts] : null;
            Vector2[] uvs = anyUvs ? new Vector2[totalVerts] : null;
            Vector3[] axisVerts = new Vector3[parts.Count];

            int vo = 0;
            for (int pi = 0; pi < parts.Count; pi++)
            {
                ObjPart part = parts[pi];
                for (int i = 0; i < part.Verts.Count; i++)
                {
                    Vector3 p = part.Verts[i];
                    if (blenderAxis) p = new Vector3(p.x, p.z, -p.y);
                    verts[vo + i] = p;
                    if (normals != null)
                    {
                        Vector3 n = part.Normals[i];
                        if (blenderAxis) n = new Vector3(n.x, n.z, -n.y);
                        normals[vo + i] = FlipN(normalized(n), flipWinding);
                    }
                    if (uvs != null) uvs[vo + i] = part.Uvs[i];
                }
                vo += part.Verts.Count;
            }

            mesh.vertices = verts;
            if (normals != null) mesh.normals = normals;
            if (uvs != null) mesh.uv = uvs;

            // 贴图缓存：同一张图只加载一次；失败记录到 texMissing。
            Dictionary<string, Texture2D> texCache =
                new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            List<Texture2D> textures = new List<Texture2D>();
            Material[] materials = new Material[parts.Count];
            int texMissing = 0;

            vo = 0;
            for (int pi = 0; pi < parts.Count; pi++)
            {
                ObjPart part = parts[pi];
                int[] tris = new int[part.Tris.Count];
                for (int i = 0; i < part.Tris.Count; i++)
                {
                    int idx = part.Tris[i] + vo;
                    tris[i] = idx;
                }
                if (flipWinding)
                {
                    // 交换每个三角形的第 2、3 个顶点，修正朝内/朝外的显示
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int tmp = tris[t + 1];
                        tris[t + 1] = tris[t + 2];
                        tris[t + 2] = tmp;
                    }
                }
                mesh.SetTriangles(tris, pi, false);
                vo += part.Verts.Count;

                MtlDef def = null;
                if (!string.IsNullOrEmpty(part.Material) && mtls != null) mtls.TryGetValue(part.Material, out def);
                materials[pi] = CreateMaterial(def, mtlDir, texCache, textures);
                if (def != null && materials[pi] != null && materials[pi].mainTexture == null && !string.IsNullOrEmpty(def.MapKd))
                    texMissing++;
            }

            if (normals == null) mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            ModelAsset asset = new ModelAsset();
            asset.SourcePath = objPath;
            asset.CacheKey = key;
            asset.Mesh = mesh;
            asset.Materials = materials;
            asset.Textures = textures.ToArray();
            asset.Bounds = mesh.bounds;
            if (texMissing > 0)
                LogWarn("模型 " + Path.GetFileName(objPath) + " 有 " + texMissing + " 张 Kd 贴图没找到");
            LogInfo("已加载模型 " + Path.GetFileName(objPath) + "：材质 " + parts.Count
                    + " / 顶点 " + totalVerts + " / 三角形 " + (totalTris / 3));
            return asset;
        }

        /// <summary>销毁模型资源并释放贴图。</summary>
        internal static void DestroyAsset(ModelAsset asset)
        {
            if (asset == null) return;
            try
            {
                if (asset.Mesh != null) UnityEngine.Object.Destroy(asset.Mesh);
            }
            catch (Exception) { }
            try
            {
                if (asset.Materials != null)
                {
                    for (int i = 0; i < asset.Materials.Length; i++)
                        if (asset.Materials[i] != null) UnityEngine.Object.Destroy(asset.Materials[i]);
                }
            }
            catch (Exception) { }
            try
            {
                if (asset.Textures != null)
                {
                    for (int i = 0; i < asset.Textures.Length; i++)
                        if (asset.Textures[i] != null) UnityEngine.Object.Destroy(asset.Textures[i]);
                }
            }
            catch (Exception) { }
            asset.Mesh = null;
            asset.Materials = null;
            asset.Textures = null;
            asset.RefCount = 0;
        }

        // ================================================================== 材质 / 贴图

        private static Material CreateMaterial(MtlDef def, string mtlDir,
            Dictionary<string, Texture2D> texCache, List<Texture2D> ownedTextures)
        {
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            Material mat = new Material(sh != null ? sh : Shader.Find("Sprites/Default"));
            string matName = (def != null && !string.IsNullOrEmpty(def.Name)) ? def.Name : "default";
            mat.name = "nsw_" + matName;

            if (def != null)
            {
                Color c = new Color(def.Kd.x, def.Kd.y, def.Kd.z, Mathf.Clamp01(def.Alpha));
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
                mat.color = c;
                if (mat.HasProperty("_Glossiness"))
                    mat.SetFloat("_Glossiness", Mathf.Clamp01(Mathf.Sqrt(def.Ns / 1000f)));
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            }

            if (def != null && !string.IsNullOrEmpty(def.MapKd))
            {
                string texPath = ResolveTexture(def.MapKd, mtlDir);
                if (texPath != null)
                {
                    Texture2D tex = null;
                    if (texCache != null) texCache.TryGetValue(texPath, out tex);
                    if (tex == null)
                    {
                        tex = LoadTexture(texPath);
                        if (tex != null)
                        {
                            if (texCache != null) texCache[texPath] = tex;
                            if (ownedTextures != null) ownedTextures.Add(tex);
                        }
                    }
                    if (tex != null) mat.mainTexture = tex;
                }
            }
            return mat;
        }

        /// <summary>解析贴图相对路径（绝对路径 / 相对 MTL 目录 / 兼容反斜杠、引号）。</summary>
        internal static string ResolveTexture(string name, string dir)
        {
            if (string.IsNullOrEmpty(name)) return null;
            name = name.Trim().Trim('"');
            name = name.Replace('\\', '/');
            try
            {
                if (Path.IsPathRooted(name) && File.Exists(name)) return name;

                string[] candidates = new string[]
                {
                    name,
                    name.Replace('/', Path.DirectorySeparatorChar),
                    Path.GetFileName(name),
                };
                for (int c = 0; c < candidates.Length; c++)
                {
                    if (string.IsNullOrEmpty(candidates[c])) continue;
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string p = Path.Combine(dir, candidates[c]);
                        if (File.Exists(p)) return p;
                    }
                }

                // 大小写不敏感兜底：逐级匹配目录/文件名
                if (!string.IsNullOrEmpty(dir))
                {
                    string found = FindFileIgnoreCase(dir, name);
                    if (found != null) return found;
                    found = FindFileIgnoreCase(dir, Path.GetFileName(name));
                    if (found != null) return found;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static Texture2D LoadTexture(string path)
        {
            try
            {
                byte[] data = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                tex.name = Path.GetFileName(path);
                if (!tex.LoadImage(data))
                {
                    LogWarn("贴图格式不支持（" + Path.GetExtension(path) + "）：" + Path.GetFileName(path));
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.filterMode = FilterMode.Bilinear;
                tex.Apply(false, true);
                return tex;
            }
            catch (Exception ex)
            {
                LogWarn("读贴图失败 " + Path.GetFileName(path) + "：" + ex.Message);
                return null;
            }
        }

        // ================================================================== 解析辅助

        private static void AppendFace(string[] p, List<Vector3> v, List<Vector3> vn, List<Vector2> vt, ObjPart part)
        {
            int n = p.Length - 1;
            if (n < 3) return;
            for (int k = 1; k + 2 <= n; k++)
            {
                if (!AddVertex(p[1], v, vn, vt, part)) continue;
                if (!AddVertex(p[k + 1], v, vn, vt, part)) continue;
                if (!AddVertex(p[k + 2], v, vn, vt, part)) continue;
            }
        }

        private static bool AddVertex(string token, List<Vector3> v, List<Vector3> vn, List<Vector2> vt, ObjPart part)
        {
            string[] parts = token.Split('/');
            int vi = ParseIndex(parts.Length > 0 ? parts[0] : "0", v.Count);
            int ti = parts.Length > 1 ? ParseIndex(parts[1], vt.Count) : -1;
            int ni = parts.Length > 2 ? ParseIndex(parts[2], vn.Count) : -1;
            if (vi < 0 || vi >= v.Count) return false;

            part.Verts.Add(v[vi]);
            if (ti >= 0 && ti < vt.Count) part.Uvs.Add(vt[ti]);
            else { part.Uvs.Add(Vector2.zero); part.HasUvs = false; }
            if (ni >= 0 && ni < vn.Count) part.Normals.Add(vn[ni]);
            else { part.Normals.Add(Vector3.up); part.HasNormals = false; }
            part.Tris.Add(part.Verts.Count - 1);
            return true;
        }

        private static int ParseIndex(string s, int count)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            int idx;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx)) return -1;
            if (idx > 0) return idx - 1;
            if (idx < 0) return count + idx;
            return -1;
        }

        private static string TailName(string line, string key)
        {
            string rest = line.Substring(key.Length).Trim();
            if (rest.Length == 0) return null;
            string[] p = rest.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < p.Length; i++)
            {
                if (p[i].StartsWith("-", StringComparison.Ordinal)) { i++; continue; }
                return p[i];
            }
            return null;
        }

        private static float PF(string s)
        {
            float f;
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : 0f;
        }

        private static Vector3 normalized(Vector3 v)
        {
            return v.sqrMagnitude > 1e-12f ? v.normalized : Vector3.up;
        }

        private static Vector3 FlipN(Vector3 n, bool flip)
        {
            return flip ? -n : n;
        }

        /// <summary>读取 OBJ 的 mtllib 并返回实际存在的 MTL 路径（找不到返回 null）。</summary>
        internal static string FindMtlPath(string objPath, string objDir)
        {
            try
            {
                string mtlName = null;
                string[] lines = File.ReadAllLines(objPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("mtllib", StringComparison.OrdinalIgnoreCase))
                    {
                        mtlName = line.Substring(6).Trim().Trim('"');
                        break;
                    }
                }
                if (string.IsNullOrEmpty(mtlName)) return null;
                mtlName = mtlName.Replace('\\', '/');

                string direct = Path.Combine(objDir, mtlName.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(direct)) return direct;
                direct = Path.Combine(objDir, Path.GetFileName(mtlName));
                if (File.Exists(direct)) return direct;
                return FindFileIgnoreCase(objDir, mtlName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>在 dir 下按大小写不敏感逐级查找相对路径 rel。</summary>
        internal static string FindFileIgnoreCase(string dir, string rel)
        {
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(rel)) return null;
            rel = rel.Replace('\\', '/').TrimStart('/');
            try
            {
                string cur = dir;
                string[] segs = rel.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < segs.Length; i++)
                {
                    bool last = i == segs.Length - 1;
                    if (last)
                    {
                        string[] files = Directory.GetFiles(cur);
                        for (int f = 0; f < files.Length; f++)
                        {
                            if (string.Equals(Path.GetFileName(files[f]), segs[i], StringComparison.OrdinalIgnoreCase))
                                return files[f];
                        }
                        return null;
                    }
                    string next = null;
                    string[] dirs = Directory.GetDirectories(cur);
                    for (int d = 0; d < dirs.Length; d++)
                    {
                        if (string.Equals(Path.GetFileName(dirs[d]), segs[i], StringComparison.OrdinalIgnoreCase))
                        {
                            next = dirs[d];
                            break;
                        }
                    }
                    if (next == null) return null;
                    cur = next;
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>读写文本时统一使用 UTF-8（无 BOM）；模型文件按系统默认编码兜底。</summary>
        internal static Encoding TextEncoding
        {
            get { return new UTF8Encoding(false); }
        }

        /// <summary>输出信息日志。</summary>
        internal static void LogInfo(string message)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogInfo(LogTag + message);
            }
            catch (Exception) { }
        }

        /// <summary>输出警告日志。</summary>
        internal static void LogWarn(string message)
        {
            try
            {
                if (Suite.Log != null) Suite.Log.LogWarning(LogTag + message);
            }
            catch (Exception) { }
        }
    }
}
