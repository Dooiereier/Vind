namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using Assets.Scripts;
    using HarmonyLib;
    using UnityEngine;

    /// <summary>
    /// Harmony transpilers that make only the aerodynamic code use air velocity (see <see cref="WindPhysics"/>).
    /// The <c>SurfaceVelocity</c> getter itself is never patched: wheels, engines and the vertical-speed display read it too.
    /// Each patch is applied on its own; a target that changed in a game update is skipped with a log line.
    /// </summary>
    public static class WindPatches
    {
        private const string FixedUpdateName = "ModApi.GameLoop.Interfaces.IFlightFixedUpdate.FlightFixedUpdate";

        private static readonly MethodInfo AirVelocityMethod = AccessTools.Method(typeof(WindPhysics), nameof(WindPhysics.AirVelocity));
        private static readonly MethodInfo DragVelocityMethod = AccessTools.Method(typeof(WindPhysics), nameof(WindPhysics.DragVelocity));
        private static readonly MethodInfo AirVelocityWingMethod = AccessTools.Method(typeof(WindPhysics), nameof(WindPhysics.AirVelocityWing));
        private static readonly MethodInfo ParachuteVelocityMethod = AccessTools.Method(typeof(WindPhysics), nameof(WindPhysics.ParachuteFrameVelocity));

        public static void Apply(Harmony harmony)
        {
            // Body drag: BodyScript passes SurfaceVelocity into DragPhysics.InitializeFrame.
            Patch(harmony, "Assets.Scripts.Craft.BodyScript", FixedUpdateName, nameof(ReplaceSurfaceVelocity), "body drag");

            // Water drag below Juno's 1 m/s cut-off (WindPhysics.DragVelocity raises such a velocity, ApplyDrag's density scaled).
            try
            {
                var type = AccessTools.TypeByName("Assets.Scripts.Craft.BodyScript");
                var applyDrag = type == null ? null : AccessTools.Method(type, "ApplyDrag", new[] { typeof(float) });
                if (applyDrag == null)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Wind patch for slow water drag skipped: BodyScript.ApplyDrag not found.");
                }
                else
                {
                    harmony.Patch(applyDrag, prefix: new HarmonyMethod(typeof(WindPhysics), nameof(WindPhysics.DragDensity)));
                    Debug.Log(Mod.LogPrefix + "Wind patch for slow water drag applied.");
                }
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Wind patch for slow water drag failed: " + e);
            }

            // Wing and fin lift and drag (fins are wing parts in Juno), with turbulence at each wing's own position.
            Patch(harmony, "UnityFS.Wing", "Simulate", nameof(ReplaceWingVelocity), "wings");

            // Parachutes: canopy opening angle (SurfaceVelocity) and drag force (FrameSurfaceVelocity).
            Patch(harmony, "Assets.Scripts.Craft.Parts.Modifiers.ParachuteScript", FixedUpdateName, nameof(ReplaceParachuteVelocities), "parachutes");
        }

        private static void Patch(Harmony harmony, string typeName, string methodName, string transpiler, string label)
        {
            try
            {
                var type = AccessTools.TypeByName(typeName);
                var method = type == null ? null : AccessTools.Method(type, methodName);
                if (method == null)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Wind patch for " + label + " skipped: " + typeName + "." + methodName + " not found.");
                    return;
                }

                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(WindPatches), transpiler));
                Debug.Log(Mod.LogPrefix + "Wind patch for " + label + " applied.");
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Wind patch for " + label + " failed: " + e);
            }
        }

        /// <summary>Swaps the one <c>get_SurfaceVelocity</c> call for <see cref="WindPhysics.DragVelocity"/>.</summary>
        private static IEnumerable<CodeInstruction> ReplaceSurfaceVelocity(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            int count = 0;
            foreach (var instruction in code)
            {
                if (IsGetter(instruction, "get_SurfaceVelocity", "BodyScript"))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = DragVelocityMethod;
                    count++;
                }
            }

            return Check(code, count, 1, original);
        }

        /// <summary>Wing: body.SurfaceVelocity → AirVelocityWing(body, this), so each wing feels turbulence at its own position.</summary>
        private static IEnumerable<CodeInstruction> ReplaceWingVelocity(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            int count = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (IsGetter(code[i], "get_SurfaceVelocity", "BodyScript"))
                {
                    InsertThisAndCall(code, i, AirVelocityWingMethod);
                    i++;
                    count++;
                }
            }

            return Check(code, count, 1, original);
        }

        /// <summary>The stack holds the getter's target; push "this" too and call <paramref name="helper"/>(target, this). Labels move to the inserted load.</summary>
        private static void InsertThisAndCall(List<CodeInstruction> code, int index, MethodInfo helper)
        {
            var loadThis = new CodeInstruction(OpCodes.Ldarg_0);
            loadThis.labels.AddRange(code[index].labels);
            code[index].labels.Clear();
            code[index].opcode = OpCodes.Call;
            code[index].operand = helper;
            code.Insert(index, loadThis);
        }

        /// <summary>Parachute: SurfaceVelocity → AirVelocity, and frame.FrameSurfaceVelocity → ParachuteFrameVelocity(frame, this).</summary>
        private static IEnumerable<CodeInstruction> ReplaceParachuteVelocities(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            int count = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (IsGetter(code[i], "get_SurfaceVelocity", "BodyScript"))
                {
                    code[i].opcode = OpCodes.Call;
                    code[i].operand = AirVelocityMethod;
                    count++;
                }
                else if (IsGetter(code[i], "get_FrameSurfaceVelocity", "ReferenceFrame"))
                {
                    InsertThisAndCall(code, i, ParachuteVelocityMethod);
                    i++;
                    count++;
                }
            }

            return Check(code, count, 2, original);
        }

        private static bool IsGetter(CodeInstruction instruction, string name, string typeNameEnd)
        {
            return (instruction.opcode == OpCodes.Call || instruction.opcode == OpCodes.Callvirt)
                && instruction.operand is MethodInfo method
                && method.Name == name
                && method.DeclaringType != null
                && method.DeclaringType.Name.EndsWith(typeNameEnd, StringComparison.Ordinal);
        }

        /// <summary>Refuses the patch (Harmony keeps the original method) when the game code no longer looks as expected.</summary>
        private static IEnumerable<CodeInstruction> Check(List<CodeInstruction> code, int found, int expected, MethodBase original)
        {
            if (found != expected)
            {
                throw new InvalidOperationException(string.Format(
                    "{0}.{1}: expected {2} velocity read(s), found {3}; game code changed, patch not applied.",
                    original?.DeclaringType?.Name, original?.Name, expected, found));
            }

            return code;
        }
    }
}
