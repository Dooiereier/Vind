namespace Weather
{
    using System.Reflection;
    using HarmonyLib;
    using ModApi.Craft;
    using ModApi.Craft.Parts;
    using ModApi.Flight.GameView;
    using UnityEngine;

    /// <summary>
    /// Air velocity for the patched aerodynamics: ground-relative velocity minus the craft's wind plus turbulence
    /// at that part's position, in frame (Unity world) axes.
    /// </summary>
    public static class WindPhysics
    {
        /// <summary>Replaces <c>IBodyScript.SurfaceVelocity</c> in body drag and in the parachute canopy angle (turbulence at the body's centre of mass).</summary>
        public static Vector3 AirVelocity(IBodyScript body)
        {
            Vector3 surfaceVelocity = body.SurfaceVelocity;
            var rigidBody = body.RigidBody;
            return surfaceVelocity - WindInFrame(body.CraftScript, rigidBody != null ? rigidBody.worldCenterOfMass : (Vector3?)null);
        }

        /// <summary>
        /// Replaces <c>IBodyScript.SurfaceVelocity</c> in <c>Wing.Simulate</c> (wings and fins). Turbulence is sampled at the
        /// wing's aerodynamic centre (about mid-span), not its root, so left and right wings meet different air and the craft rolls.
        /// </summary>
        public static Vector3 AirVelocityWing(IBodyScript body, object wing)
        {
            Vector3 surfaceVelocity = body.SurfaceVelocity;
            var component = wing as Component;
            return surfaceVelocity - WindInFrame(body.CraftScript, component != null ? WingCentre(component) : (Vector3?)null);
        }

        private static FieldInfo _wingCentreField;

        /// <summary>Wing's aerodynamic centre in frame space (kept by the game in wing-local space; last step's value is fine). Falls back to the wing origin.</summary>
        private static Vector3 WingCentre(Component wing)
        {
            var transform = wing.transform;
            if (_wingCentreField == null)
            {
                _wingCentreField = AccessTools.Field(wing.GetType(), "_aerodynamicCenterLocalSpace");
            }

            return _wingCentreField?.GetValue(wing) is Vector3 local ? transform.TransformPoint(local) : transform.position;
        }

        /// <summary>Replaces <c>IReferenceFrame.FrameSurfaceVelocity</c> in the parachute force; <paramref name="chute"/> is the ParachuteScript.</summary>
        public static Vector3 ParachuteFrameVelocity(IReferenceFrame frame, object chute)
        {
            Vector3 frameVelocity = frame.FrameSurfaceVelocity;
            var script = chute as PartModifierScript;
            return frameVelocity - WindInFrame(script?.PartScript?.CraftScript, script != null ? script.transform.position : (Vector3?)null);
        }

        /// <summary>
        /// The craft's wind as a frame vector, plus turbulence at <paramref name="framePoint"/> when given;
        /// zero when there is no wind or no craft.
        /// </summary>
        private static Vector3 WindInFrame(ICraftScript craftScript, Vector3? framePoint)
        {
            if (craftScript == null)
            {
                return Vector3.zero;
            }

            var node = craftScript.CraftNode;
            var wind = CraftWind.Get(node);
            Vector3d total = wind.Velocity;

            // Craft on the ground: wind scaled by the "Wind on landed craft" setting (Juno's wheels have little sideways grip,
            // so side wind turned landed craft at once, user).
            if (node.InContactWithPlanet)
            {
                total *= WeatherSettings.Instance.LandedWind.Value / 100.0;
            }
            var frame = craftScript.ReferenceFrame;
            if (framePoint.HasValue && wind.TurbulenceSigma > 0)
            {
                total += CraftWind.GustAt(node, frame.FrameToPlanetPosition(framePoint.Value));
            }

            if (total.sqrMagnitude < 1e-6)
            {
                return Vector3.zero;
            }

            return (Vector3)frame.PlanetToFrameVector(total);
        }
    }
}
