using UnityEngine;

namespace F4PhantomMod
{
    public sealed class F4Slats : MonoBehaviour
    {
        public Aircraft Aircraft;
        public F4DamageNode[] Skins;
        public Transform[] Flaps;
        public float[] Amounts = new float[4];

        public bool AutomaticOut { get; private set; }
        public bool Blowback { get; private set; }
        public float Alpha { get; private set; }
        public float EquivalentSpeed { get; private set; }
        public bool CommandedOut { get; private set; }

        public float MainDeployAverage => (Amounts != null && Amounts.Length >= 2) ? 0.5f * (Amounts[0] + Amounts[1]) : 0f;
        public float OuterDeployAverage => (Amounts != null && Amounts.Length >= 4) ? 0.5f * (Amounts[2] + Amounts[3]) : 0f;

        internal static bool Healthy(UnitPart part)
        {
            return part != null && part.hitPoints > 0f && !part.IsDetached();
        }

        internal static bool HealthyNode(F4DamageNode node)
        {
            return node != null && !node.hasDetachedVisual && !node.isFragmentedVisual && Healthy(node.linkedPart);
        }

        internal void BindRuntimeReferences(Aircraft ac, Transform visualRoot)
        {
            if (ac != null)
            {
                Aircraft = ac;
            }
            if (Skins == null || Skins.Length != 10)
            {
                Skins = new F4DamageNode[10];
            }
            if (Flaps == null || Flaps.Length != 2)
            {
                Flaps = new Transform[2];
            }

            Transform searchRoot = visualRoot != null
                ? visualRoot
                : (Aircraft != null && Aircraft.cockpit != null ? Aircraft.cockpit.transform : transform);

            if (searchRoot == null)
            {
                return;
            }

            foreach (var tr in searchRoot.GetComponentsInChildren<Transform>(true))
            {
                if (tr == null) continue;
                string nm = tr.name;
                if (nm == "F4E_FlapL_Pivot") Flaps[0] = tr;
                else if (nm == "F4E_FlapR_Pivot") Flaps[1] = tr;
                else if (nm.StartsWith("F4E_Slat_", System.StringComparison.Ordinal))
                {
                    for (int i = 0; i < F4SlatGeometry.Names.Length; i++)
                    {
                        if (nm == "F4E_Slat_" + F4SlatGeometry.Names[i])
                        {
                            Skins[i] = tr.GetComponent<F4DamageNode>();
                            break;
                        }
                    }
                }
            }
        }

        private void LateUpdate()
        {
            if (Aircraft == null || Skins == null || Skins.Length != 10)
            {
                return;
            }

            Rigidbody rb = (Aircraft.cockpit != null && Aircraft.cockpit.rb != null)
                ? Aircraft.cockpit.rb
                : Aircraft.rb;
            if (rb == null)
            {
                return;
            }

            Transform refTr = (Aircraft.cockpit != null) ? Aircraft.cockpit.transform : Aircraft.transform;
            Vector3 localAirVel = refTr.InverseTransformDirection(rb.linearVelocity - Aircraft.GetWindVelocity());
            Alpha = (localAirVel.sqrMagnitude > 1f)
                ? (Mathf.Atan2(-localAirVel.y, localAirVel.z) * Mathf.Rad2Deg)
                : 0f;
            EquivalentSpeed = localAirVel.magnitude * Mathf.Sqrt(Mathf.Max(0f, Aircraft.airDensity) / 1.225f);

            if (Alpha >= 8f && EquivalentSpeed > 25f)
            {
                AutomaticOut = true;
            }
            else if (Alpha <= 6f || EquivalentSpeed < 20f)
            {
                AutomaticOut = false;
            }

            if (EquivalentSpeed >= 300.94974f)
            {
                Blowback = true;
            }
            else if (EquivalentSpeed <= 290.66086f)
            {
                Blowback = false;
            }

            bool flapsOut = false;
            if (Flaps != null)
            {
                for (int i = 0; i < Flaps.Length; i++)
                {
                    Transform fl = Flaps[i];
                    if (fl != null && Quaternion.Angle(fl.localRotation, Quaternion.identity) > 1f)
                    {
                        flapsOut = true;
                        break;
                    }
                }
            }

            bool gearDown = Aircraft.gearDeployed &&
                            Aircraft.gearState != LandingGear.GearState.LockedRetracted &&
                            Aircraft.gearState != LandingGear.GearState.Retracting;

            CommandedOut = !Blowback && (AutomaticOut || gearDown || flapsOut);

            if (!Healthy(Aircraft.cockpit))
            {
                return;
            }

            for (int j = 0; j < 4; j++)
            {
                F4DamageNode node = Skins[j];
                if (HealthyNode(node))
                {
                    Amounts[j] = Mathf.MoveTowards(Amounts[j], CommandedOut ? 1f : 0f, Time.deltaTime / 1.1f);
                    ApplyPose(j);
                }
            }
        }

        private void ApplyPose(int index)
        {
            bool outer = index >= 2;
            int side = (index % 2 != 0) ? 1 : -1;
            float amount = Amounts[index];

            Quaternion rot = F4SlatGeometry.Rotation(side, outer, amount);
            Vector3 trans = F4SlatGeometry.Translation(outer, amount);

            Transform tr = Skins[index].transform;
            tr.localPosition = trans;
            tr.localRotation = rot;

            if (outer)
            {
                return;
            }

            for (int i = 0; i < 3; i++)
            {
                int linkIdx = index * 3 + i;
                F4DamageNode linkNode = Skins[linkIdx + 4];
                if (HealthyNode(linkNode))
                {
                    Vector3 span = rot * (F4SlatGeometry.Pins[linkIdx] - F4SlatGeometry.Pivots[index])
                                   + F4SlatGeometry.Pivots[index]
                                   + trans
                                   - F4SlatGeometry.Pivots[linkIdx + 4];
                    Transform linkTr = linkNode.transform;
                    linkTr.localRotation = Quaternion.LookRotation(span, Vector3.up);
                    linkTr.localPosition = span.normalized * (span.magnitude - F4SlatGeometry.LinkLengths[linkIdx]);
                    linkTr.localScale = Vector3.one;
                }
            }
        }
    }
}
