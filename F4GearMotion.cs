using UnityEngine;

namespace F4PhantomMod
{
    internal static class F4GearMotion
    {
        internal static readonly Vector3 DoorLampPosition = new Vector3(0f, -0.40188882f, 5.6033764f);
        internal static readonly Quaternion DoorLampRotation = Quaternion.Euler(138f, 0f, 0f);

        private static readonly Vector3 NoseSideHinge = new Vector3(0.26f, -0.16f, 4.62f);
        private static readonly Vector3 NoseSideAxis = new Vector3(0.018203031f, -0.020292437f, 0.99962837f);

        internal static Quaternion MainRotation(bool left, float fraction)
        {
            return Quaternion.Slerp(
                Quaternion.identity,
                Quaternion.Euler(0f, left ? -21f : 21f, left ? 88f : -88f),
                fraction);
        }

        internal static float MainProgress(float master)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((master - 0.15f) / 0.6f));
        }

        internal static Mesh RebaseMainLegDoor(Mesh closed, bool left)
        {
            if (closed == null) return null;
            Quaternion rot = MainRotation(left, 1f);
            Quaternion invRot = Quaternion.Inverse(rot);
            Vector3 pivot = new Vector3(left ? -2.68f : 2.68f, -0.08f, -1.28f);
            Vector3 hinge = F4GearArticulation.Hinges[left ? 1 : 2];
            Vector3 baseShift = pivot + hinge - rot * hinge;

            Mesh mesh = UnityEngine.Object.Instantiate(closed);
            Vector3[] verts = mesh.vertices;
            Vector3[] norms = mesh.normals;
            Vector4[] tangs = mesh.tangents;
            for (int i = 0; i < verts.Length; i++)
            {
                verts[i] = invRot * (verts[i] - baseShift);
                norms[i] = invRot * norms[i];
                Vector3 t = invRot * new Vector3(tangs[i].x, tangs[i].y, tangs[i].z);
                tangs[i] = new Vector4(t.x, t.y, t.z, tangs[i].w);
            }
            mesh.name = "F4 rigid main leg door " + (left ? "L" : "R");
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.tangents = tangs;
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static void PoseMainDoor(Transform door, bool left, int kind, float master)
        {
            if (door == null) return;

            Vector3 hinge;
            Vector3 axis;
            float maxAngle;
            switch (kind)
            {
                case 0:
                    hinge = new Vector3(-1.24114f, -0.16718f, -1.1044f);
                    axis = new Vector3(0.00628f, 0.03182f, 0.76089f);
                    maxAngle = 95f;
                    break;
                case 1:
                    hinge = new Vector3(-2.89671f, -0.08835f, -1.44359f);
                    axis = Vector3.forward;
                    maxAngle = -100f;
                    break;
                default:
                    hinge = new Vector3(-0.24685f, -0.1653f, -0.85f);
                    axis = new Vector3(0f, 0.00064f, 0.73996f);
                    maxAngle = 45f;
                    break;
            }

            if (!left)
            {
                hinge.x = -hinge.x;
                axis = new Vector3(axis.x, -axis.y, -axis.z);
            }

            float closeT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((master - 0.78f) / 0.22f));
            Quaternion q = Quaternion.AngleAxis(maxAngle * (1f - closeT), axis.normalized);
            door.localRotation = q;
            door.localPosition = hinge - q * hinge;
        }

        internal static bool IsLampGlassFace(int face)
        {
            return face >= 1054 && face <= 1079;
        }

        internal static void PoseNoseSideDoor(Transform door, float progress)
        {
            if (door == null) return;
            float closeT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - 0.72f) / 0.26f));
            Quaternion q = Quaternion.AngleAxis(100f * (1f - closeT), NoseSideAxis);
            door.localRotation = q;
            door.localPosition = NoseSideHinge - q * NoseSideHinge;
        }
    }

    internal static class F4NoseDoorMotion
    {
        internal static readonly Vector3 Hinge = new Vector3(0f, -0.43847856f, 5.931091f);

        internal static void Pose(Transform part, float master)
        {
            if (part == null) return;
            float closeT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((master - 0.72f) / 0.28f));
            Quaternion q = Quaternion.AngleAxis(-130f * (1f - closeT), Vector3.right);
            part.localRotation = q;
            part.localPosition = Hinge - q * Hinge;
        }
    }

    internal static class F4NoseGearFiniteActuator
    {
        internal static readonly Vector3 Pin = new Vector3(0.105f, 0.176f, 0f);
        internal static readonly Vector3 Mount = new Vector3(0.105f, 0.28f, -1.06f);
        internal const float RodOverlap = 0.67f;
        internal const float RodEndInset = 0.065f;

        internal static Quaternion Rotation(Vector3 from, Vector3 to)
        {
            return Quaternion.AngleAxis(Mathf.Atan2(Vector3.Cross(from, to).x, Vector3.Dot(from, to)) * Mathf.Rad2Deg, Vector3.right);
        }

        internal static float RodScale(float distance)
        {
            float num = distance - RodOverlap - RodEndInset;
            float rest = (Pin - Mount).magnitude - RodOverlap - RodEndInset;
            return Mathf.Max(0.05f, num / rest);
        }

        internal static void PoseEye(Quaternion braceRotation, ref Vector3 p, ref Vector3 n, ref Vector3 tangent)
        {
            p = Pin + braceRotation * (p - Pin);
            n = braceRotation * n;
            tangent = braceRotation * tangent;
        }
    }

    internal static class F4MainGearClearanceV02
    {
        internal const float RodEndInset = 0.05f;
        internal const float SourceRodStart = 0.25219616f;
        internal const float RodLength = 0.32799184f;
        internal const float BarrelRear = 0.05f;
        internal const float BarrelFront = 0.29219615f;
        internal const float BoreRear = 0.06f;
        internal const float BoreRadius = 0.018f;
        internal const float HoseUpperY = -0.322f;
        internal const float HoseLowerY = -0.90969336f;
        internal const float HoseSpan = 0.58769333f;

        internal static Vector3 Pin(int station)
        {
            return new Vector3((station == 1) ? -0.02f : 0.02f, 0.02f, -0.20686448f);
        }

        internal static Vector3 Mount(int station)
        {
            return new Vector3((station == 1) ? 0.6f : -0.6f, 0f, -0.095792755f);
        }

        internal static void PoseRod(int station, Quaternion braceRotation, ref Vector3 p, ref Vector3 n, ref Vector3 tangent)
        {
            Vector3 pin = Pin(station);
            p = pin + braceRotation * (p - pin);
            n = braceRotation * n;
            tangent = braceRotation * tangent;
        }

        internal static void PoseHose(float compression, ref Vector3 p, ref Vector3 n, ref Vector3 tangent)
        {
            float y = p.y;
            float t = Mathf.Clamp01((HoseUpperY - y) / HoseSpan);
            p.y += compression * t;
            if (y < HoseUpperY && y > HoseLowerY)
            {
                float scale = Mathf.Max(0.05f, 1f - compression / HoseSpan);
                n.y /= scale;
                tangent.y *= scale;
            }
        }
    }

    internal static class F4MainTorqueLinks
    {
        internal struct Pose
        {
            internal Vector3 A;
            internal Vector3 B;
            internal Vector3 C;
            internal Vector3 Elbow;
            internal Quaternion Upper;
            internal Quaternion Lower;

            internal Vector3 Point(int role, Vector3 point)
            {
                return (role != 20) ? (Elbow + Lower * (point - B)) : (A + Upper * (point - A));
            }

            internal Vector3 Direction(int role, Vector3 direction)
            {
                return ((role == 20) ? Upper : Lower) * direction;
            }
        }

        internal static Pose Solve(int station, float totalCompression)
        {
            float sign = (station == 1) ? 1f : -1f;
            Vector3 a = new Vector3(sign * 0.026037892f, -0.3614426f, -0.076039486f);
            Vector3 b = new Vector3(sign * 0.034662403f, -0.6562962f, -0.06656169f);
            Vector3 c = new Vector3(sign * 0.039626285f, -0.89682966f, -0.04708747f);
            Vector3 planeNormal = new Vector3(sign * 0.98420817f, 0.03436992f, 0.17364602f).normalized;

            Vector3 cMoved = c + Vector3.up * totalCompression;
            cMoved -= planeNormal * Vector3.Dot(cMoved - c, planeNormal);
            Vector3 ac = cMoved - a;
            float acLen = ac.magnitude;
            Vector3 acDir = ac / Mathf.Max(acLen, 1e-6f);

            float abLen = (b - a).magnitude;
            float bcLen = (c - b).magnitude;
            float along = (abLen * abLen - bcLen * bcLen + acLen * acLen) / (2f * Mathf.Max(acLen, 1e-6f));
            float perp = Mathf.Sqrt(Mathf.Max(0f, abLen * abLen - along * along));
            Vector3 bendDir = (b - a - acDir * Vector3.Dot(b - a, acDir)).normalized;
            Vector3 elbow = a + acDir * along + bendDir * perp;

            return new Pose
            {
                A = a,
                B = b,
                C = c,
                Elbow = elbow,
                Upper = Quaternion.FromToRotation(b - a, elbow - a),
                Lower = Quaternion.FromToRotation(c - b, cMoved - elbow)
            };
        }
    }
}
