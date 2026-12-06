using System;
using System.Collections.Generic;
using UnityEngine;

namespace Suilt.RgbLight
{
    /// <summary>光效用的网格/材质小工具：加法混合材质 + 程序生成的锥体/球体网格。</summary>
    internal static class Gfx
    {
        private static Shader _additive;

        internal static Shader AdditiveShader()
        {
            if (_additive != null) return _additive;
            string[] names =
            {
                "Particles/Additive",
                "Legacy Shaders/Particles/Additive",
                "Mobile/Particles/Additive",
                "Sprites/Default",
                "Unlit/Transparent"
            };
            for (int i = 0; i < names.Length; i++)
            {
                var s = Shader.Find(names[i]);
                if (s != null)
                {
                    _additive = s;
                    break;
                }
            }
            return _additive;
        }

        internal static Material AdditiveMaterial(Color c, float alpha)
        {
            var sh = AdditiveShader();
            var m = new Material(sh != null ? sh : Shader.Find("Unlit/Color"));
            m.hideFlags = HideFlags.DontSave;
            Tint(m, c, alpha);
            m.renderQueue = 3000;
            try { m.SetInt("_ZWrite", 0); } catch (Exception) { }
            try { m.SetInt("_Cull", 0); } catch (Exception) { }
            return m;
        }

        internal static void Tint(Material m, Color c, float alpha)
        {
            if (m == null) return;
            Color tint = new Color(c.r, c.g, c.b, Mathf.Clamp01(alpha));
            try
            {
                if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", tint);
                if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>低模 UV 球（光晕用），顶点色全 1，由材质 tint 控制颜色/透明度。</summary>
        internal static Mesh SphereMesh(float radius, int rings, int segs)
        {
            if (rings < 2) rings = 2;
            if (segs < 3) segs = 3;
            var verts = new List<Vector3>((rings + 1) * (segs + 1));
            var uvs = new List<Vector2>(verts.Capacity);
            var tris = new List<int>(rings * segs * 6);

            for (int r = 0; r <= rings; r++)
            {
                float theta = Mathf.PI * r / rings;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);
                for (int s = 0; s <= segs; s++)
                {
                    float phi = Mathf.PI * 2f * s / segs;
                    verts.Add(new Vector3(sinT * Mathf.Cos(phi), cosT, sinT * Mathf.Sin(phi)) * radius);
                    uvs.Add(new Vector2((float)s / segs, (float)r / rings));
                }
            }
            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
            }

            var mesh = new Mesh();
            mesh.name = "RgbHaloSphere";
            mesh.hideFlags = HideFlags.DontSave;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 光柱锥体：锥尖在原点，沿 +Z 展开到 length，末端半径 radius；
        /// 顶点色 alpha 从锥尖 1 渐变到末端 0（配合加法材质就是一道会淡出的光）。
        /// </summary>
        internal static Mesh ConeMesh(float length, float radius, int segs)
        {
            if (segs < 6) segs = 6;
            if (length < 0.5f) length = 0.5f;
            if (radius < 0.05f) radius = 0.05f;

            var verts = new List<Vector3>(segs * 2 + 2);
            var colors = new List<Color>(verts.Capacity);
            var tris = new List<int>(segs * 12);

            // 0 = 锥尖
            verts.Add(Vector3.zero);
            colors.Add(new Color(1f, 1f, 1f, 1f));

            for (int i = 0; i <= segs; i++)
            {
                float a = Mathf.PI * 2f * i / segs;
                verts.Add(new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, length));
                colors.Add(new Color(1f, 1f, 1f, 0f));
            }

            for (int i = 1; i <= segs; i++)
            {
                // 外侧
                tris.Add(0); tris.Add(i); tris.Add(i + 1);
                // 内侧（双面可见）
                tris.Add(0); tris.Add(i + 1); tris.Add(i);
            }

            var mesh = new Mesh();
            mesh.name = "RgbBeamCone";
            mesh.hideFlags = HideFlags.DontSave;
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
