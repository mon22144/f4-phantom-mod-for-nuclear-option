using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace F4PhantomMod
{
    public sealed class F4GearArticulation : MonoBehaviour
    {
        public Mesh Source;
        public Transform Wheel;
        public Vector3 BaseWheelPosition;
        public int Station;
        public float Steering;
        public float FoldProgress;
        public Quaternion WheelRotation;

        public static readonly Vector3[] Hinges = new Vector3[3]
        {
            new Vector3(0f, 0.32f, 0.02f),
            new Vector3(0.04f, 0.12f, -0.1f),
            new Vector3(-0.04f, 0.12f, -0.1f)
        };

        public static readonly Vector3 LampPosition = new Vector3(0f, -0.515f, 0.312f);

        private static readonly Vector3[] BracePins = new Vector3[3]
        {
            F4NoseGearFiniteActuator.Pin,
            F4MainGearClearanceV02.Pin(1),
            F4MainGearClearanceV02.Pin(2)
        };

        private static readonly Vector3[] BraceMounts = new Vector3[3]
        {
            F4NoseGearFiniteActuator.Mount,
            F4MainGearClearanceV02.Mount(1),
            F4MainGearClearanceV02.Mount(2)
        };

        private static readonly float[] RodOverlaps = new float[3] { 0.67f, 0.1f, 0.1f };
        private static readonly Vector3 SteeringPivot = new Vector3(0f, -0.55f, 0.055f);

        private static readonly Vector3[] LinkA = new Vector3[2]
        {
            new Vector3(-0.09033f, -0.5848f, 0.08707f),
            new Vector3(0.09033f, -0.5848f, 0.08707f)
        };

        private static readonly Vector3[] LinkB = new Vector3[2]
        {
            new Vector3(-0.20518f, -0.89782f, 0.19781f),
            new Vector3(0.20518f, -0.89782f, 0.19781f)
        };

        private static readonly Vector3[] LinkC = new Vector3[2]
        {
            new Vector3(-0.09032f, -1.21207f, 0.08706f),
            new Vector3(0.09032f, -1.21207f, 0.08706f)
        };

        private readonly Vector3[] linkElbows = new Vector3[2];
        private readonly Quaternion[] linkUpper = new Quaternion[2];
        private readonly Quaternion[] linkLower = new Quaternion[2];

        private static byte[][] roles;

        private Mesh mesh;
        private Vector3[] original;
        private Vector3[] normal;
        private Vector3[] positions;
        private Vector3[] normals;
        private Vector4[] tangent;
        private Vector4[] tangents;
        private byte[] vertexRoles;
        private int[] movingVertices;

        private float lastCompression = float.NaN;
        private float lastSteering = float.NaN;
        private Quaternion lastFold;

        internal float FoldCompression => (Station != 0) ? (0.32f * Mathf.SmoothStep(0f, 1f, FoldProgress)) : 0f;

        internal static void ConfigureForAlignment(F4WheelAlignment alignment, int station)
        {
            if (alignment == null || alignment.Visual == null || alignment.Wheel == null)
            {
                return;
            }
            var art = alignment.Visual.GetComponent<F4GearArticulation>();
            if (art == null)
            {
                art = alignment.Visual.gameObject.AddComponent<F4GearArticulation>();
            }
            alignment.Assembly = art;
            var mf = alignment.Visual.GetComponent<MeshFilter>();
            if (mf != null && art.Source == null)
            {
                art.Source = mf.sharedMesh;
            }
            art.Wheel = alignment.Wheel;
            art.BaseWheelPosition = alignment.Wheel.localPosition;
            art.WheelRotation = alignment.RestRotation;
            art.Station = station;
            art.Initialize();
            if (alignment.Frame != null)
            {
                alignment.Frame.SetPositionAndRotation(alignment.Wheel.TransformPoint(alignment.Centre), alignment.Visual.rotation);
            }
        }

        private void Awake()
        {
            Initialize();
        }

        private void Initialize()
        {
            if (mesh != null || Source == null)
            {
                return;
            }

            if (roles == null)
            {
                using Stream stream = typeof(F4GearArticulation).Assembly.GetManifestResourceStream("F4PhantomMod.gear-clearance-roles.bin");
                if (stream == null)
                {
                    throw new FileNotFoundException("Missing embedded resource F4PhantomMod.gear-clearance-roles.bin");
                }
                using var reader = new BinaryReader(stream);
                if (reader.ReadInt32() != 3 || reader.ReadInt32() != 3)
                {
                    throw new InvalidDataException("Invalid gear-clearance-roles.bin header");
                }
                roles = new byte[3][];
                for (int i = 0; i < 3; i++)
                {
                    roles[i] = reader.ReadBytes(reader.ReadInt32());
                }
            }

            int[] triangles = Source.triangles;
            Vector3[] vertices = Source.vertices;
            Vector3[] srcNormals = Source.normals;
            Vector4[] srcTangents = Source.tangents;
            Vector2[] srcUv = Source.uv;

            if (Station < 0 || Station >= roles.Length ||
                triangles.Length / 3 != roles[Station].Length ||
                srcNormals.Length != vertices.Length ||
                srcTangents.Length != vertices.Length ||
                srcUv.Length != vertices.Length)
            {
                Plugin.Log.LogError(
                    $"[F4GearArticulation] Audited mesh mismatch: station={Station}, faces={triangles.Length / 3}/{(Station >= 0 && Station < roles.Length ? roles[Station].Length : -1)}, " +
                    $"verts={vertices.Length}, norms={srcNormals.Length}, tangs={srcTangents.Length}, uv={srcUv.Length}");
                return;
            }

            original = new Vector3[triangles.Length];
            normal = new Vector3[triangles.Length];
            tangent = new Vector4[triangles.Length];
            Vector2[] outUv = new Vector2[triangles.Length];
            vertexRoles = new byte[triangles.Length];

            for (int j = 0; j < triangles.Length; j++)
            {
                int vIdx = triangles[j];
                original[j] = vertices[vIdx];
                normal[j] = srcNormals[vIdx];
                tangent[j] = srcTangents[vIdx];
                outUv[j] = srcUv[vIdx];
                vertexRoles[j] = roles[Station][j / 3];
            }

            positions = new Vector3[triangles.Length];
            normals = new Vector3[triangles.Length];
            tangents = new Vector4[triangles.Length];
            movingVertices = Enumerable.Range(0, triangles.Length).Where(idx => vertexRoles[idx] != 0).ToArray();

            for (int k = 0; k < triangles.Length; k++)
            {
                if (vertexRoles[k] == 0)
                {
                    positions[k] = original[k];
                    normals[k] = normal[k].normalized;
                    Vector3 t = new Vector3(tangent[k].x, tangent[k].y, tangent[k].z).normalized;
                    tangents[k] = new Vector4(t.x, t.y, t.z, tangent[k].w);
                }
            }

            mesh = new Mesh { name = "F4 articulated gear " + Station };
            if (triangles.Length > 65000)
            {
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }
            mesh.MarkDynamic();
            mesh.vertices = original;
            mesh.normals = normal;
            mesh.tangents = tangent;
            mesh.uv = outUv;
            mesh.triangles = Enumerable.Range(0, triangles.Length).ToArray();
            mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        public Vector3 WheelCentre(float compression, Quaternion spin, Vector3 meshCenter)
        {
            Vector3 pos = BaseWheelPosition + Vector3.up * (compression + FoldCompression);
            if (Station != 0)
            {
                return pos + WheelRotation * spin * meshCenter;
            }
            return SteeringPivot + Quaternion.Euler(0f, Steering, 0f) * (pos - SteeringPivot + WheelRotation * spin * meshCenter);
        }

        private static Vector3 Joint(Vector3 a, Vector3 b, Vector3 c, float compression)
        {
            Vector3 cMoved = c + Vector3.up * compression;
            float abLen = (b - a).magnitude;
            float bcLen = (c - b).magnitude;
            Vector3 ac = cMoved - a;
            float clamped = Mathf.Clamp(ac.magnitude, Mathf.Abs(abLen - bcLen) + 1e-5f, abLen + bcLen - 1e-5f);
            Vector3 acDir = ac.normalized;
            Vector3 bendDir = (b - a - acDir * Vector3.Dot(b - a, acDir)).normalized;
            float along = (abLen * abLen - bcLen * bcLen + clamped * clamped) / (2f * clamped);
            float perp = Mathf.Sqrt(Mathf.Max(0f, abLen * abLen - along * along));
            return a + acDir * along + bendDir * perp;
        }

        public void Render(float compression, Quaternion spin)
        {
            Initialize();
            if (mesh == null || Wheel == null)
            {
                return;
            }

            compression += FoldCompression;
            Quaternion steerRot = Quaternion.Euler(0f, (Station == 0) ? Steering : 0f, 0f);
            Wheel.localPosition = (Station == 0)
                ? (SteeringPivot + steerRot * (BaseWheelPosition + Vector3.up * compression - SteeringPivot))
                : (BaseWheelPosition + Vector3.up * compression);
            Wheel.localRotation = steerRot * WheelRotation * spin;

            Quaternion localRot = transform.localRotation;
            if (Mathf.Abs(compression - lastCompression) < 1e-5f &&
                Mathf.Abs(Steering - lastSteering) < 0.0001f &&
                localRot.Equals(lastFold))
            {
                return;
            }

            bool foldChanged = float.IsNaN(lastCompression) || !localRot.Equals(lastFold);
            lastCompression = compression;
            lastSteering = Steering;
            lastFold = localRot;

            Vector3 pin = BracePins[Station];
            Vector3 mount = BraceMounts[Station];
            float overlap = RodOverlaps[Station];
            Quaternion invFold = Quaternion.Inverse(localRot);
            Vector3 mountInStrut = Hinges[Station] + invFold * (mount - Hinges[Station]);
            Vector3 restDir = (pin - mount).normalized;
            Vector3 curVec = pin - mountInStrut;
            Vector3 curDir = curVec.normalized;
            Quaternion braceRot = (Station == 0)
                ? F4NoseGearFiniteActuator.Rotation(restDir, curDir)
                : Quaternion.FromToRotation(restDir, curDir);
            float rodScale = (Station == 0) ? F4NoseGearFiniteActuator.RodScale(curVec.magnitude) : 1f;
            float pistonScale = Mathf.Max(0.01f, 1f - compression / 0.463f);
            float hoseScale = Mathf.Max(0.05f, 1f - compression / 0.599f);
            Vector3 rodBase = mount + restDir * overlap;

            linkElbows[0] = Joint(LinkA[0], LinkB[0], LinkC[0], compression);
            linkElbows[1] = Joint(LinkA[1], LinkB[1], LinkC[1], compression);
            linkUpper[0] = Quaternion.FromToRotation(LinkB[0] - LinkA[0], linkElbows[0] - LinkA[0]);
            linkUpper[1] = Quaternion.FromToRotation(LinkB[1] - LinkA[1], linkElbows[1] - LinkA[1]);
            linkLower[0] = Quaternion.FromToRotation(LinkC[0] - LinkB[0], LinkC[0] + Vector3.up * compression - linkElbows[0]);
            linkLower[1] = Quaternion.FromToRotation(LinkC[1] - LinkB[1], LinkC[1] + Vector3.up * compression - linkElbows[1]);

            F4MainTorqueLinks.Pose mainLinks = (Station == 0)
                ? default
                : F4MainTorqueLinks.Solve(Station, compression);

            for (int idx = 0; idx < movingVertices.Length; idx++)
            {
                int vi = movingVertices[idx];
                int role = vertexRoles[vi];
                if (!foldChanged && role >= 9 && role <= 12)
                {
                    continue;
                }

                Vector3 p = original[vi];
                Vector3 n = normal[vi];
                Vector3 t = new Vector3(tangent[vi].x, tangent[vi].y, tangent[vi].z);
                bool steered = Station == 0 && role >= 1 && role <= 8;

                switch (role)
                {
                    case 1:
                        p.y += compression;
                        break;
                    case 2:
                        p.y = -0.396f + (p.y + 0.396f) * pistonScale;
                        n.y /= pistonScale;
                        t.y *= pistonScale;
                        break;
                    case 3:
                    case 4:
                    case 5:
                    case 6:
                    {
                        int sideIdx = (role >= 5) ? 1 : 0;
                        bool isUpper = role == 3 || role == 5;
                        Quaternion lRot = isUpper ? linkUpper[sideIdx] : linkLower[sideIdx];
                        Vector3 lFrom = isUpper ? LinkA[sideIdx] : LinkB[sideIdx];
                        Vector3 lTo = isUpper ? LinkA[sideIdx] : linkElbows[sideIdx];
                        p = lRot * (p - lFrom) + lTo;
                        n = lRot * n;
                        t = lRot * t;
                        break;
                    }
                    case 7:
                        if (Station > 0)
                        {
                            F4MainGearClearanceV02.PoseHose(compression, ref p, ref n, ref t);
                        }
                        else
                        {
                            float hT = Mathf.Clamp01((-0.321f - p.y) / 0.599f);
                            p.y += hT * compression;
                            n.y /= hoseScale;
                            t.y *= hoseScale;
                        }
                        break;
                    case 9:
                        p = Hinges[Station] + invFold * (p - Hinges[Station]);
                        n = invFold * n;
                        t = invFold * t;
                        break;
                    case 10:
                        p = mountInStrut + braceRot * (p - mount);
                        n = braceRot * n;
                        t = braceRot * t;
                        break;
                    case 11:
                    {
                        Vector3 rel = p - rodBase;
                        float along = Vector3.Dot(rel, restDir);
                        p = mountInStrut + curDir * overlap + braceRot * (rel + restDir * (along * (rodScale - 1f)));
                        n = braceRot * (n + restDir * (Vector3.Dot(n, restDir) * (1f / rodScale - 1f)));
                        t = braceRot * (t + restDir * (Vector3.Dot(t, restDir) * (rodScale - 1f)));
                        break;
                    }
                    case 12:
                        if (Station == 0)
                        {
                            F4NoseGearFiniteActuator.PoseEye(braceRot, ref p, ref n, ref t);
                        }
                        else
                        {
                            F4MainGearClearanceV02.PoseRod(Station, braceRot, ref p, ref n, ref t);
                        }
                        break;
                    case 20:
                    case 21:
                        p = mainLinks.Point(role, p);
                        n = mainLinks.Direction(role, n);
                        t = mainLinks.Direction(role, t);
                        break;
                }

                if (steered)
                {
                    p = SteeringPivot + steerRot * (p - SteeringPivot);
                    n = steerRot * n;
                    t = steerRot * t;
                }

                positions[vi] = p;
                normals[vi] = n.normalized;
                t.Normalize();
                tangents[vi] = new Vector4(t.x, t.y, t.z, tangent[vi].w);
            }

            mesh.vertices = positions;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.RecalculateBounds();
        }

        private void OnDestroy()
        {
            if (mesh != null)
            {
                UnityEngine.Object.Destroy(mesh);
            }
        }
    }
}
