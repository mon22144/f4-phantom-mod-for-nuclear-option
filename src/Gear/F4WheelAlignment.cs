using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace F4PhantomMod
{
    public sealed class F4GearLink : MonoBehaviour
    {
        public LandingGear Gear;
        public AeroPart Owner;
        public Aircraft Aircraft;
        public int Station; // 0 = Nose, 1 = MainL, 2 = MainR
        public bool Broken;
    }

    public sealed class F4WheelAlignment : MonoBehaviour
    {
        public LandingGear Gear;
        public F4GearLink State;
        public Transform Visual;
        public Transform Wheel;
        public Transform Frame;
        public Transform Unsprung;
        public Transform Axle;
        public Transform NativeWheel;
        public float Radius;
        public Mesh WheelMesh;
        public Vector3 Centre;
        public Quaternion RestRotation;
        public F4GearArticulation Assembly;

        private static readonly AccessTools.FieldRef<LandingGear, float> SteeringAngle =
            AccessTools.FieldRefAccess<LandingGear, float>("steeringAngle");
        private static readonly AccessTools.FieldRef<LandingGear, float> SuspensionTravel =
            AccessTools.FieldRefAccess<LandingGear, float>("suspensionTravel");
        private static readonly AccessTools.FieldRef<LandingGear, float> CompressionDistance =
            AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        private static readonly AccessTools.FieldRef<LandingGear, RaycastHit> GroundHit =
            AccessTools.FieldRefAccess<LandingGear, RaycastHit>("hit");
        private static readonly AccessTools.FieldRef<LandingGear, float> FoldAmount =
            AccessTools.FieldRefAccess<LandingGear, float>("foldAmount");
        private static readonly AccessTools.FieldRef<LandingGear, float> MaximumCompression =
            AccessTools.FieldRefAccess<LandingGear, float>("maxCompression");

        private static T Read<T>(object o, string n) => Traverse.Create(o).Field(n).GetValue<T>();
        private static void Set(object o, string n, object v) => Traverse.Create(o).Field(n).SetValue(v);

        private static Transform Child(Transform parent, string name, Vector3 position)
        {
            Transform tr = new GameObject(name).transform;
            tr.SetParent(parent, false);
            tr.localPosition = position;
            return tr;
        }

        public static void ConfigureStation(Aircraft aircraft, LandingGear gear, Transform visualStrut, Transform wheelTr, int station)
        {
            if (aircraft == null || gear == null || visualStrut == null || wheelTr == null)
            {
                return;
            }
            if (gear.GetComponent<F4WheelAlignment>() != null)
            {
                return;
            }

            string label = (station == 0) ? "Nose" : ((station == 1) ? "MainL" : "MainR");

            F4GearLink link = gear.GetComponent<F4GearLink>() ?? gear.gameObject.AddComponent<F4GearLink>();
            link.Gear = gear;
            link.Owner = Read<AeroPart>(gear, "attachedPart");
            link.Aircraft = aircraft;
            link.Station = station;

            F4WheelAlignment align = gear.gameObject.AddComponent<F4WheelAlignment>();
            align.Gear = gear;
            align.State = link;
            align.Wheel = wheelTr;
            align.Visual = visualStrut;

            MeshFilter wheelMf = wheelTr.GetComponent<MeshFilter>();
            if (wheelMf == null || wheelMf.sharedMesh == null)
            {
                return;
            }
            align.WheelMesh = wheelMf.sharedMesh;

            Vector3 axleDir;
            if (station == 1)
            {
                axleDir = new Vector3(0.99939173f, 0.03487332f, -0.00014525f);
            }
            else if (station == 2)
            {
                axleDir = new Vector3(0.9993899f, -0.03492544f, 0.00014582f);
            }
            else
            {
                axleDir = Vector3.right;
            }

            align.RestRotation = Quaternion.FromToRotation(Vector3.right, axleDir);
            Mesh srcMesh = align.WheelMesh;
            Vector3 center = srcMesh.bounds.center;
            Quaternion invRot = Quaternion.Inverse(align.RestRotation);

            Mesh fitted = UnityEngine.Object.Instantiate(srcMesh);
            fitted.name = "F4 fitted axle " + label;
            fitted.vertices = srcMesh.vertices.Select(p => invRot * (p - center)).ToArray();
            fitted.normals = srcMesh.normals.Select(n => invRot * n).ToArray();
            fitted.tangents = srcMesh.tangents.Select(t =>
            {
                Vector3 rt = invRot * new Vector3(t.x, t.y, t.z);
                return new Vector4(rt.x, rt.y, rt.z, t.w);
            }).ToArray();
            fitted.RecalculateBounds();

            align.WheelMesh = fitted;
            wheelMf.sharedMesh = fitted;
            align.Centre = Vector3.zero;
            wheelTr.localPosition += center;
            wheelTr.localRotation = align.RestRotation;

            // Keep child brake discs, thermal glow meshes, and brake lights aligned with the recentered wheel hub!
            for (int ci = 0; ci < wheelTr.childCount; ci++)
            {
                Transform ch = wheelTr.GetChild(ci);
                if (ch == null) continue;
                ch.localPosition = invRot * (ch.localPosition - center);
                ch.localRotation = invRot * ch.localRotation;
            }

            var wheelNode = wheelTr.GetComponent<F4DamageNode>();
            if (wheelNode != null)
            {
                wheelNode.CaptureInitialOffsets();
            }

            Bounds wb = align.WheelMesh.bounds;
            align.Radius = Mathf.Max(wb.size.y, wb.size.z) * 0.5f;

            Transform frameParent = (link.Owner != null) ? link.Owner.transform : visualStrut.parent;
            align.Frame = Child(frameParent, "F4E_PhysicalWheel_" + label, Vector3.zero);
            align.Frame.SetPositionAndRotation(
                wheelTr.TransformPoint(align.Centre) - frameParent.up * ((station == 0) ? 0.18f : 0.22f),
                visualStrut.rotation);

            if (station != 0)
            {
                Set(gear, "suspensionTravel", 0.44f);
                Set(gear, "maxCompression", 0.438f);
            }

            float travel = Read<float>(gear, "suspensionTravel");
            Transform castPt = Child(align.Frame, "Ground cast", Vector3.up * (travel - align.Radius));
            align.Unsprung = Child(align.Frame, "Unsprung axle", Vector3.zero);
            align.Unsprung.localRotation = align.RestRotation;
            align.Axle = Child(align.Unsprung, "Friction axle", Vector3.zero);
            align.NativeWheel = Child(align.Unsprung, "Native wheel", Vector3.zero);

            Set(gear, "castPoint", castPt);
            Set(gear, "bumpStop", castPt.gameObject);
            Set(gear, "unsprung", align.Unsprung.gameObject);
            Set(gear, "axle", align.Axle);
            Set(gear, "wheels", new Transform[1] { align.NativeWheel });
            Set(gear, "wheelRadius", align.Radius);

            Array joints = Read<Array>(gear, "joints");
            if (joints != null)
            {
                Set(gear, "joints", Array.CreateInstance(joints.GetType().GetElementType(), 0));
            }

            F4GearArticulation.ConfigureForAlignment(align, station);
        }

        public static void MarkBroken(LandingGear gear)
        {
            F4GearLink link = (gear != null) ? gear.GetComponent<F4GearLink>() : null;
            if (link != null)
            {
                link.Broken = true;
            }
        }

        public static float FittedRadius(LandingGear gear, float fallback)
        {
            F4WheelAlignment align = (gear != null) ? gear.GetComponent<F4WheelAlignment>() : null;
            return (align != null && align.Radius > 0.01f) ? align.Radius : fallback;
        }

        public static void SetSteering(LandingGear gear, float angle)
        {
            F4WheelAlignment align = (gear != null) ? gear.GetComponent<F4WheelAlignment>() : null;
            if (align?.Assembly != null)
            {
                align.Assembly.Steering = angle;
            }
        }

        public static void SetFold(LandingGear gear, float fraction)
        {
            F4WheelAlignment align = (gear != null) ? gear.GetComponent<F4WheelAlignment>() : null;
            if (align?.Assembly == null) return;
            align.Assembly.FoldProgress = fraction;
            if (align.Assembly.Station != 0)
            {
                MaximumCompression(gear) = 0.438f - align.Assembly.FoldCompression;
            }
        }

        public static void Sync(LandingGear gear, Vector3 unloadedPivot)
        {
            F4WheelAlignment align = (gear != null) ? gear.GetComponent<F4WheelAlignment>() : null;
            if (align == null || (align.State != null && align.State.Broken) || align.Visual == null || align.Wheel == null)
            {
                return;
            }
            var visDn = align.Visual.GetComponent<F4DamageNode>();
            if (visDn != null && (visDn.hasDetachedVisual || visDn.hasDetachedIntoDebrisClone))
            {
                return;
            }

            if (align.Assembly != null)
            {
                align.Visual.localPosition = unloadedPivot;
                Quaternion spin = align.Wheel.localRotation;
                float nativeSteer = SteeringAngle(gear);
                align.Frame.SetPositionAndRotation(
                    align.Visual.TransformPoint(align.Assembly.WheelCentre(0f, spin, align.Centre)),
                    align.Visual.rotation * Quaternion.Euler(0f, align.Assembly.Steering - nativeSteer, 0f));

                float travel = SuspensionTravel(gear);
                float compression = Mathf.Clamp(CompressionDistance(gear), 0f, travel);
                RaycastHit hit = GroundHit(gear);
                if (hit.collider != null && FoldAmount(gear) < 0.2f)
                {
                    compression = Mathf.Clamp(
                        Vector3.Dot(hit.point + align.Frame.up * align.Radius - align.Frame.position, align.Frame.up),
                        0f,
                        travel);
                }

                align.Assembly.Render(compression, spin);
                align.Unsprung.SetPositionAndRotation(
                    align.Wheel.TransformPoint(align.Centre),
                    align.Visual.rotation * Quaternion.Euler(0f, align.Assembly.Steering, 0f) * align.RestRotation);
                align.NativeWheel.localRotation = spin;
            }
            else
            {
                Vector3 wheelOff = align.Visual.TransformVector(align.Wheel.localPosition + align.Wheel.localRotation * align.Centre);
                float steer = SteeringAngle(gear);
                align.Frame.SetPositionAndRotation(
                    align.Visual.parent.TransformPoint(unloadedPivot) + wheelOff,
                    align.Visual.rotation * Quaternion.Inverse(Quaternion.Euler(0f, steer, 0f)));
                float comp = Mathf.Clamp(CompressionDistance(gear), 0f, SuspensionTravel(gear));
                align.Unsprung.localPosition = Vector3.up * comp;
                align.Unsprung.localRotation = Quaternion.Euler(0f, steer, 0f);
                RaycastHit hit = GroundHit(gear);
                if (hit.collider != null && FoldAmount(gear) < 0.2f)
                {
                    align.Unsprung.position = hit.point + align.Frame.up * align.Radius;
                }
                align.Visual.position = align.Unsprung.position - wheelOff;
                align.NativeWheel.localRotation = align.Wheel.localRotation;
            }
        }

        private void LateUpdate()
        {
            if (State != null && State.Broken && Wheel != null && Frame != null)
            {
                Frame.SetPositionAndRotation(Wheel.TransformPoint(Centre), Wheel.rotation);
                Unsprung.localPosition = Vector3.zero;
                Unsprung.localRotation = Quaternion.identity;
                NativeWheel.localRotation = Quaternion.identity;
            }
        }

        private void OnDestroy()
        {
            if (WheelMesh != null && WheelMesh.name.StartsWith("F4 fitted axle ", StringComparison.Ordinal))
            {
                UnityEngine.Object.Destroy(WheelMesh);
            }
        }
    }
}
