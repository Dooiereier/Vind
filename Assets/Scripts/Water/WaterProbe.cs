namespace Weather
{
    using System;
    using System.Text;
    using Assets.Scripts;
    using UnityEngine;
    using UnityEngine.Rendering;

    /// <summary>
    /// One-time investigation for a new wave model (logged to Player.log, once per game start): Juno's water material (shader,
    /// every property with its type and value, keywords), the graphics card's support for compute shaders and texture
    /// formats, and a test of the mod's own compute shader (fills a texture on the GPU and reads one value back).
    /// </summary>
    public static class WaterProbe
    {
        private const string ComputePath = "Assets/Scripts/Water/Shader/WaveProbe.compute";
        private static bool _done;

        public static void Run(Material water)
        {
            if (_done || water == null)
            {
                return;
            }

            _done = true;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine(Mod.LogPrefix + "Water probe (for a new wave model):");
                var shader = water.shader;
                sb.AppendLine("  Material: " + water.name + ", shader: " + (shader != null ? shader.name : "-") + ", queue " + water.renderQueue
                    + ", passes " + water.passCount);
                if (shader != null)
                {
                    int count = shader.GetPropertyCount();
                    for (int i = 0; i < count; i++)
                    {
                        string name = shader.GetPropertyName(i);
                        var type = shader.GetPropertyType(i);
                        string value;
                        switch (type)
                        {
                            case ShaderPropertyType.Float:
                            case ShaderPropertyType.Range:
                                value = water.GetFloat(name).ToString("0.####");
                                break;
                            case ShaderPropertyType.Color:
                                value = water.GetColor(name).ToString();
                                break;
                            case ShaderPropertyType.Vector:
                                value = water.GetVector(name).ToString();
                                break;
                            case ShaderPropertyType.Texture:
                                var tex = water.GetTexture(name);
                                value = tex == null ? "none" : tex.name + " " + tex.width + "x" + tex.height + " " + tex.dimension
                                    + " scale " + water.GetTextureScale(name) + " offset " + water.GetTextureOffset(name);
                                break;
                            default:
                                value = "?";
                                break;
                        }

                        sb.AppendLine("    " + name + " (" + type + ", \"" + shader.GetPropertyDescription(i) + "\") = " + value);
                    }
                }

                sb.AppendLine("  Keywords: " + string.Join(" ", water.shaderKeywords));
                sb.AppendLine("  GPU: " + SystemInfo.graphicsDeviceName + ", " + SystemInfo.graphicsDeviceType + ", shader level "
                    + SystemInfo.graphicsShaderLevel + ", compute " + SystemInfo.supportsComputeShaders + ", async readback "
                    + SystemInfo.supportsAsyncGPUReadback + ", ARGBHalf RT " + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                    + ", RGFloat RT " + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGFloat) + ", max texture " + SystemInfo.maxTextureSize);
                sb.AppendLine("  Compute test: " + ComputeTest());
                Debug.Log(sb.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning(Mod.LogPrefix + "Water probe failed: " + e);
            }
        }

        private static string ComputeTest()
        {
            if (!SystemInfo.supportsComputeShaders)
            {
                return "not supported by this GPU / graphics API";
            }

            var cs = Mod.Instance.ResourceLoader.LoadAsset<ComputeShader>(ComputePath);
            if (cs == null)
            {
                return "compute shader not found in the mod (" + ComputePath + ")";
            }

            var rt = new RenderTexture(64, 64, 0, RenderTextureFormat.ARGBHalf) { enableRandomWrite = true };
            try
            {
                rt.Create();
                int kernel = cs.FindKernel("Fill");
                cs.SetTexture(kernel, "Result", rt);
                cs.Dispatch(kernel, 8, 8, 1);
                var read = new Texture2D(64, 64, TextureFormat.RGBAHalf, false, true);
                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                read.Apply();
                RenderTexture.active = previous;
                var c = read.GetPixel(10, 20);
                UnityEngine.Object.Destroy(read);
                bool ok = Mathf.Abs(c.r - 10 / 64f) < 0.01f && Mathf.Abs(c.g - 20 / 64f) < 0.01f;
                return (ok ? "OK" : "WRONG RESULT") + " (pixel 10,20 = " + c + ")";
            }
            finally
            {
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }
    }
}
