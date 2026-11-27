namespace Weather
{
    using System.Collections.Generic;
    using Assets.Scripts;
    using UnityEngine;
    using UnityEngine.Rendering;

    /// <summary>
    /// Step 1 of the real-waves plan (Drafts/real-waves-plan.md, risk 1): can single near sea tiles get another material and keep
    /// it through Juno's tile rebuilds? Juno draws every sea tile each frame through Vind's DrawQuads hook
    /// (WhitecapLayer.DrawWater), so the swap is decided per draw and nothing has to survive a rebuild. Tiles within NearRange
    /// of the camera are drawn with a copy of Juno's water material (refreshed from the original every frame, as Juno updates
    /// that one): unchanged (should look like Juno's) or marked. Stock water "Near-sea tile test", off by default.
    /// </summary>
    public static class NearTileTest
    {
        private const float NearRange = 4000;   // m from the camera to the tile's nearest bounds point
        private static readonly Dictionary<Material, Material> Copies = new Dictionary<Material, Material>();
        private static readonly Dictionary<Material, int> Refreshed = new Dictionary<Material, int>();
        private static int _countFrame = -1, _count, _lastLoggedCount = -1;
        private static float _nextLog, _nearestDist;
        private static string _nearestInfo = "";

        private const string BlendLookup = "_distanceBlendLookup";

        public static bool On => WeatherSettings.Instance.NearTileTest.Value > 0;

        private static bool Marked => WeatherSettings.Instance.NearTileTest.Value == 2;

        private static bool _diffLogged;
        private static Material _solid;

        /// <summary>The material to draw this tile with: a refreshed copy of Juno's for near tiles, else the original.</summary>
        public static Material Pick(Mesh mesh, Matrix4x4 matrix, Material material, Camera camera, out bool near)
        {
            near = false;
            var cam = camera != null ? camera : Camera.main;
            if (mesh == null || material == null || cam == null)
            {
                return material;
            }

            var bounds = mesh.bounds;
            Vector3 center = matrix.MultiplyPoint3x4(bounds.center);
            Vector3 scale = matrix.lossyScale;
            float radius = Vector3.Scale(bounds.extents, scale).magnitude;
            float dist = Mathf.Max(0, Vector3.Distance(cam.transform.position, center) - radius);
            if (dist > NearRange)
            {
                return material;
            }

            near = true;
            if (Marked)
            {
                // "Solid colour": the near tiles drawn with a plain opaque shader instead of water. If they do not turn into a flat
                // colour, the visible near sea is not what this draw makes (the marked copy showed no change at all, user).
                if (_solid == null)
                {
                    var shader = Shader.Find("Hidden/Internal-Colored");
                    if (shader != null)
                    {
                        _solid = new Material(shader) { name = "Vind near test solid", hideFlags = HideFlags.DontSave, renderQueue = material.renderQueue };
                        _solid.SetInt("_SrcBlend", (int)BlendMode.One);
                        _solid.SetInt("_DstBlend", (int)BlendMode.Zero);
                        _solid.SetInt("_ZWrite", 1);
                        _solid.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                        _solid.SetInt("_Cull", (int)CullMode.Off);
                        _solid.color = Color.red;
                        Debug.Log(Mod.LogPrefix + "Near-sea tile test: solid colour material ready.");
                    }
                    else
                    {
                        Debug.LogWarning(Mod.LogPrefix + "Near-sea tile test: Hidden/Internal-Colored not found.");
                    }
                }

                if (_solid != null)
                {
                    Count(mesh, scale, bounds, dist);
                    return _solid;
                }
            }

            if (!Copies.TryGetValue(material, out var copy) || copy == null)
            {
                copy = new Material(material) { name = material.name + " (Vind near test)", hideFlags = HideFlags.DontSave };
                Copies[material] = copy;
            }

            // Juno updates its own material every frame (waves, time, reflections): refreshed once per frame.
            if (!Refreshed.TryGetValue(material, out int frame) || frame != Time.frameCount)
            {
                Refreshed[material] = Time.frameCount;
                if (copy.shader != material.shader)
                {
                    copy.shader = material.shader;
                }

                copy.CopyPropertiesFromMaterial(material);
                copy.shaderKeywords = material.shaderKeywords;
                // Not covered by CopyPropertiesFromMaterial (user: the copy looked bright with dark patches): Juno sets the
                // water's render queue (2100, not the shader's Transparent-50, so it draws before Vind's layer) and its
                // distance-blend table for the ripple maps as an array.
                copy.renderQueue = material.renderQueue;
                var lookup = material.GetVectorArray(BlendLookup);
                if (lookup != null && lookup.Length > 0)
                {
                    copy.SetVectorArray(BlendLookup, lookup);
                }

            }
            if (!_diffLogged)
            {
                _diffLogged = true;
                LogDifferences(material, copy);
            }

            Count(mesh, scale, bounds, dist);
            return copy;
        }

        /// <summary>Once: everything that differs between Juno's water material and the copy (user: the copy looked
        /// bright with dark patches although properties, render queue and the blend table were copied).</summary>
        private static void LogDifferences(Material a, Material b)
        {
            var sb = new System.Text.StringBuilder(Mod.LogPrefix + "Near-sea tile test, Juno's material vs copy:");
            int diffs = 0;
            void Add(string what)
            {
                diffs++;
                sb.Append("\n  " + what);
            }

            if (a.shader != b.shader)
            {
                Add("shader " + a.shader?.name + " vs " + b.shader?.name);
            }

            if (a.renderQueue != b.renderQueue)
            {
                Add("render queue " + a.renderQueue + " vs " + b.renderQueue);
            }

            if (string.Join(" ", a.shaderKeywords) != string.Join(" ", b.shaderKeywords))
            {
                Add("keywords [" + string.Join(" ", a.shaderKeywords) + "] vs [" + string.Join(" ", b.shaderKeywords) + "]");
            }

            if (a.enableInstancing != b.enableInstancing || a.globalIlluminationFlags != b.globalIlluminationFlags || a.doubleSidedGI != b.doubleSidedGI)
            {
                Add("instancing / GI flags differ");
            }

            for (int p = 0; p < a.passCount; p++)
            {
                string pass = a.GetPassName(p);
                if (a.GetShaderPassEnabled(pass) != b.GetShaderPassEnabled(pass))
                {
                    Add("pass " + pass + " enabled " + a.GetShaderPassEnabled(pass) + " vs " + b.GetShaderPassEnabled(pass));
                }
            }

            var shader = a.shader;
            for (int p = 0; shader != null && p < shader.GetPropertyCount(); p++)
            {
                string name = shader.GetPropertyName(p);
                switch (shader.GetPropertyType(p))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        if (a.GetTexture(name) != b.GetTexture(name))
                        {
                            Add(name + " texture " + a.GetTexture(name)?.name + " vs " + b.GetTexture(name)?.name);
                        }

                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        if (a.GetVector(name) != b.GetVector(name))
                        {
                            Add(name + " " + a.GetVector(name) + " vs " + b.GetVector(name));
                        }

                        break;
                    default:
                        if (a.GetFloat(name) != b.GetFloat(name))
                        {
                            Add(name + " " + a.GetFloat(name) + " vs " + b.GetFloat(name));
                        }

                        break;
                }
            }

            foreach (var name in new[] { "_WaterReflectionTexture", "_WaterRefractionTexture", "_LastCameraDepthTexture" })
            {
                if (a.HasProperty(name) || b.HasProperty(name))
                {
                    Add(name + " own texture " + a.GetTexture(name)?.name + " vs " + b.GetTexture(name)?.name);
                }
            }

            var la = a.GetVectorArray("_distanceBlendLookup");
            var lb = b.GetVectorArray("_distanceBlendLookup");
            Add("_distanceBlendLookup " + (la == null ? "none" : la.Length.ToString()) + " vs " + (lb == null ? "none" : lb.Length.ToString()) + " entries");
            sb.Append("\n  (" + diffs + " lines)");
            Debug.Log(sb.ToString());
        }

        /// <summary>Frees the copies (switch off, leaving the flight, another planet's materials).</summary>
        public static void Clear()
        {
            foreach (var copy in Copies.Values)
            {
                if (copy != null)
                {
                    Object.Destroy(copy);
                }
            }

            Copies.Clear();
            Refreshed.Clear();
            _diffLogged = false;
            _lastLoggedCount = -1;
        }

        /// <summary>Once per frame: drop the copies when the switch is off.</summary>
        public static void Update()
        {
            if (!On && Copies.Count > 0)
            {
                Clear();
                Debug.Log(Mod.LogPrefix + "Near-sea tile test off: Juno's material on all tiles again.");
            }
        }

        // Counts swapped tiles per frame (several cameras may draw a tile; counted per draw) and logs when the count changes,
        // at most once a second: tile size, and the nearest tile's vertex count and spacing before Juno's GPU tessellation.
        private static void Count(Mesh mesh, Vector3 scale, Bounds bounds, float dist)
        {
            if (_countFrame != Time.frameCount)
            {
                if (_count != _lastLoggedCount && Time.unscaledTime >= _nextLog && _countFrame >= 0)
                {
                    _lastLoggedCount = _count;
                    _nextLog = Time.unscaledTime + 1;
                    Debug.Log(Mod.LogPrefix + "Near-sea tile test: " + _count + " tile draws swapped (within " + NearRange / 1000 + " km); nearest " + _nearestInfo + ".");
                }

                _countFrame = Time.frameCount;
                _count = 0;
                _nearestDist = float.MaxValue;
            }

            _count++;
            if (dist < _nearestDist)
            {
                _nearestDist = dist;
                var size = Vector3.Scale(bounds.size, scale);
                float edge = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
                int verts = mesh.vertexCount;
                float spacing = edge / Mathf.Max(1, Mathf.Sqrt(verts) - 1);
                _nearestInfo = "tile " + edge.ToString("0") + " m across, " + verts + " vertices (~" + spacing.ToString("0.0")
                    + " m apart before tessellation), " + dist.ToString("0") + " m away";
            }
        }
    }
}
