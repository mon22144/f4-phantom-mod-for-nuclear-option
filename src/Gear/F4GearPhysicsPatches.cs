using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace F4PhantomMod
{
    public static class F4NoseSuspension
    {
        [HarmonyPatch(typeof(LandingGear), "FixedUpdate")]
        private static class ProgressiveSupport
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> code = instructions.ToList();
                FieldInfo compForceField = AccessTools.Field(typeof(LandingGear), "compressionForce");
                FieldInfo springRateField = AccessTools.Field(typeof(LandingGear), "springRate");
                FieldInfo compDistField = AccessTools.Field(typeof(LandingGear), "compressionDistance");

                var sites = new HashSet<int>();
                for (int i = 5; i < code.Count; i++)
                {
                    if (code[i].StoresField(compForceField) &&
                        code[i - 1].opcode == OpCodes.Mul &&
                        code[i - 2].LoadsField(compDistField, false) &&
                        code[i - 3].opcode == OpCodes.Ldarg_0 &&
                        code[i - 4].LoadsField(springRateField, false) &&
                        code[i - 5].opcode == OpCodes.Ldarg_0)
                    {
                        sites.Add(i);
                    }
                }

                if (sites.Count != 1)
                {
                    Plugin.Log.LogWarning($"[F4NoseSuspension] Expected 1 spring-rate site, found {sites.Count}; skipping progressive nose suspension patch.");
                    foreach (var ci in code) yield return ci;
                    yield break;
                }

                for (int j = 0; j < code.Count; j++)
                {
                    CodeInstruction inst = code[j];
                    if (sites.Contains(j))
                    {
                        var loadSelf = new CodeInstruction(OpCodes.Ldarg_0);
                        inst.MoveLabelsTo(loadSelf);
                        loadSelf.blocks.AddRange(inst.blocks);
                        inst.blocks.Clear();
                        yield return loadSelf;
                        yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(F4NoseSuspension), nameof(SupportForce)));
                    }
                    yield return inst;
                }
            }
        }

        internal const float ProgressiveStart = 0.25f;
        internal const float ProgressiveCoefficient = 400000f;

        private static readonly AccessTools.FieldRef<LandingGear, float> Compression =
            AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");

        public static float SupportForce(float linearForce, LandingGear gear)
        {
            F4GearLink link = (gear != null) ? gear.GetComponent<F4GearLink>() : null;
            if (link == null || link.Broken || link.Station != 0)
            {
                return linearForce;
            }
            float excess = Mathf.Max(0f, Compression(gear) - ProgressiveStart);
            return linearForce + ProgressiveCoefficient * excess * excess;
        }
    }

    public static class F4NoseWheelSteering
    {
        private sealed class Command
        {
            internal float Yaw;
        }

        [HarmonyPatch(typeof(Aircraft), "FilterInputs")]
        private static class CapturePedal
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(Aircraft __instance)
            {
                Capture(__instance);
            }
        }

        [HarmonyPatch(typeof(LandingGear), "FixedUpdate")]
        private static class SteeringPath
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> code = instructions.ToList();
                FieldInfo yawField = AccessTools.Field(typeof(ControlInputs), "yaw");
                FieldInfo lockField = AccessTools.Field(typeof(LandingGear), "steeringLock");
                FieldInfo alignField = AccessTools.Field(typeof(LandingGear), "aligningStrength");

                var targets = new HashSet<int>();
                for (int i = 0; i < code.Count - 2; i++)
                {
                    if (code[i].LoadsField(yawField, false) &&
                        code[i + 1].opcode == OpCodes.Ldarg_0 &&
                        code[i + 2].LoadsField(lockField, false))
                    {
                        targets.Add(i);
                    }
                }

                if (targets.Count != 1 || code.Count(ci => ci.LoadsField(alignField, false)) != 1)
                {
                    Plugin.Log.LogWarning($"[F4NoseWheelSteering] Unexpected IL shape (targets={targets.Count}); skipping steering transpiler.");
                    foreach (var ci in code) yield return ci;
                    yield break;
                }

                for (int i = 0; i < code.Count; i++)
                {
                    CodeInstruction inst = code[i];
                    if (targets.Contains(i))
                    {
                        var loadSelf = new CodeInstruction(OpCodes.Ldarg_0);
                        inst.MoveLabelsTo(loadSelf);
                        loadSelf.blocks.AddRange(inst.blocks);
                        inst.blocks.Clear();
                        yield return loadSelf;
                        inst.opcode = OpCodes.Call;
                        inst.operand = AccessTools.Method(typeof(F4NoseWheelSteering), nameof(Pedal));
                        yield return inst;
                    }
                    else
                    {
                        yield return inst;
                        if (inst.LoadsField(alignField, false))
                        {
                            yield return new CodeInstruction(OpCodes.Ldarg_0);
                            yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(F4NoseWheelSteering), nameof(Alignment)));
                        }
                    }
                }
            }
        }

        private static readonly ConditionalWeakTable<Aircraft, Command> Commands = new ConditionalWeakTable<Aircraft, Command>();
        private static readonly AccessTools.FieldRef<LandingGear, float> Angle =
            AccessTools.FieldRefAccess<LandingGear, float>("steeringAngle");
        private static readonly AccessTools.FieldRef<LandingGear, bool> Steering =
            AccessTools.FieldRefAccess<LandingGear, bool>("steering");

        internal static void Capture(Aircraft aircraft)
        {
            if (aircraft != null && F4Loader.IsF4Aircraft(aircraft))
            {
                var inputs = aircraft.GetInputs();
                if (inputs != null)
                {
                    Commands.GetValue(aircraft, _ => new Command()).Yaw = Mathf.Clamp(inputs.yaw, -1f, 1f);
                }
            }
        }

        private static Aircraft AircraftOf(LandingGear gear)
        {
            F4GearLink link = (gear != null) ? gear.GetComponent<F4GearLink>() : null;
            if (link == null || !Steering(gear))
            {
                return null;
            }
            return link.Aircraft;
        }

        public static float Pedal(ControlInputs inputs, LandingGear gear)
        {
            Aircraft ac = AircraftOf(gear);
            if (ac == null || !Commands.TryGetValue(ac, out Command cmd))
            {
                return inputs.yaw;
            }
            return cmd.Yaw;
        }

        public static float Alignment(float native, LandingGear gear)
        {
            return (AircraftOf(gear) != null) ? 0f : native;
        }

        public static float VisualAngle(LandingGear gear, float legacyAngle)
        {
            if (gear == null)
            {
                return legacyAngle;
            }
            Aircraft ac = AircraftOf(gear);
            if (ac == null || !ac.remoteSim)
            {
                return Angle(gear);
            }
            return legacyAngle;
        }
    }

    public static class F4GearGroundTrace
    {
        private static readonly FieldInfo SpawnedMount = AccessTools.Field(typeof(Hardpoint), "spawnedPrefab");
        private static readonly AccessTools.FieldRef<Hardpoint, GameObject> ReadSpawnedMount =
            (SpawnedMount == null) ? null : AccessTools.FieldRefAccess<Hardpoint, GameObject>("spawnedPrefab");

        public static bool Linecast(Vector3 start, Vector3 end, out RaycastHit hit, int mask, LandingGear gear)
        {
            bool any = Physics.Linecast(start, end, out hit, mask);
            F4GearLink link = (gear != null) ? gear.GetComponent<F4GearLink>() : null;
            Aircraft ac = link?.Aircraft;
            if (!any || ac == null || !IsAttached(hit.collider, ac))
            {
                return any;
            }

            Vector3 dir = end - start;
            RaycastHit[] hits = Physics.RaycastAll(start, dir, dir.magnitude, mask, QueryTriggerInteraction.UseGlobal);
            hit = default;
            float best = float.PositiveInfinity;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit candidate = hits[i];
                if (candidate.distance < best && !IsAttached(candidate.collider, ac))
                {
                    hit = candidate;
                    best = candidate.distance;
                }
            }
            return !float.IsPositiveInfinity(best);
        }

        private static bool IsAttached(Collider collider, Aircraft aircraft)
        {
            if (collider == null) return false;

            UnitPart part = collider.GetComponentInParent<UnitPart>();
            if (part != null && part.parentUnit == aircraft)
            {
                return !part.IsDetached();
            }
            if (collider.GetComponentInParent<Unit>() == aircraft)
            {
                return true;
            }

            HardpointSet[] sets = aircraft.weaponManager?.hardpointSets;
            if (sets == null || ReadSpawnedMount == null)
            {
                return false;
            }
            for (int s = 0; s < sets.Length; s++)
            {
                HardpointSet set = sets[s];
                if (set?.hardpoints == null) continue;
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    Hardpoint hp = set.hardpoints[h];
                    if (hp == null) continue;
                    UnitPart hpPart = (hp.transform != null) ? hp.transform.GetComponentInParent<UnitPart>() : null;
                    if (hpPart != null && hpPart.IsDetached()) continue;
                    GameObject mount = ReadSpawnedMount(hp);
                    if (mount != null && (collider.transform == mount.transform || collider.transform.IsChildOf(mount.transform)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(LandingGear), "FixedUpdate")]
    public static class F4GearGroundTracePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = instructions.ToList();
            MethodInfo original = AccessTools.Method(typeof(Physics), nameof(Physics.Linecast), new Type[]
            {
                typeof(Vector3),
                typeof(Vector3),
                typeof(RaycastHit).MakeByRefType(),
                typeof(int)
            });
            MethodInfo replacement = AccessTools.Method(typeof(F4GearGroundTrace), nameof(F4GearGroundTrace.Linecast));

            if (list.Count(i => i.Calls(original)) != 1)
            {
                Plugin.Log.LogWarning("[F4GearGroundTracePatch] Expected 1 Physics.Linecast call; skipping ground-trace patch.");
                foreach (var ci in list) yield return ci;
                yield break;
            }

            foreach (CodeInstruction inst in list)
            {
                if (inst.Calls(original))
                {
                    var loadSelf = new CodeInstruction(OpCodes.Ldarg_0);
                    inst.MoveLabelsTo(loadSelf);
                    loadSelf.blocks.AddRange(inst.blocks);
                    inst.blocks.Clear();
                    yield return loadSelf;
                    inst.opcode = OpCodes.Call;
                    inst.operand = replacement;
                }
                yield return inst;
            }
        }
    }
}
