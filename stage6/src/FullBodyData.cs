using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace EllenJoe
{
    internal sealed class BoneDef
    {
        public string Name;
        public int Parent;
        public Vector3 LocalPos;
        public Quaternion LocalRot;
        public Vector3 LocalScale;
        public Matrix4x4 Bindpose;
        /// <summary>Inverse of the parent bone rest world rotation (character/root space at rest).</summary>
        public Quaternion InvParentRestRot;
    }

    /// <summary>
    /// Parses the .ellenfull binary written by stage6/offline/pack_full.py and builds the Unity
    /// Mesh + atlas materials once. Binary format (little endian):
    ///   magic "ELFL", u16 version, u16 boneCount, u32 vertCount, u32 triCount, u32 submeshCount,
    ///   u32 indexCount[submeshCount], (u8 len + utf8 atlasKey)[submeshCount],
    ///   bones[boneCount]: u16 nameLen + utf8 name, i16 parent, f32x3 localPos, f32x4 localRot,
    ///   f32x3 localScale, f32x16 bindpose (row-major),
    ///   f32x3 verts, f32x3 normals, f32x2 uvs, u16x4 boneIndices, f32x4 boneWeights,
    ///   u32 indices (all submeshes concatenated).
    /// </summary>
    internal sealed class FullBodyData
    {
        public Mesh Mesh;
        public Material[] Materials;
        public Texture2D[] Textures;
        public BoneDef[] Bones;
        public string[] SubmeshKeys;
        public int[] SubmeshIndexCounts;
        public Dictionary<string, int> BoneIndex;
        public int VertexCount;
        public int TriangleCount;
        public string SourcePath;

        private static readonly Dictionary<string, string> AtlasFiles = new Dictionary<string, string>
        {
            { "body", "ellen_body.png" },
            { "face", "ellen_face.png" },
            { "hair", "ellen_hair.png" },
        };

        public static FullBodyData Load(string assetDir, Material baseMaterial)
        {
            string path = Path.Combine(assetDir, "ellen_full.ellenfull");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Missing Ellen full body asset", path);
            }
            if (baseMaterial == null)
            {
                throw new InvalidOperationException("No base ULTRAKILL/Master material available for the Ellen body.");
            }

            byte[] bytes = File.ReadAllBytes(path);
            using (var ms = new MemoryStream(bytes, false))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
                if (magic != "ELFL") throw new InvalidDataException("bad magic '" + magic + "' in " + path);
                ushort version = br.ReadUInt16();
                if (version != 1) throw new InvalidDataException("unsupported .ellenfull version " + version);
                int boneCount = br.ReadUInt16();
                int vertCount = (int)br.ReadUInt32();
                int triCount = (int)br.ReadUInt32();
                int subCount = (int)br.ReadUInt32();
                if (boneCount <= 0 || vertCount <= 0 || triCount <= 0 || subCount <= 0 || subCount > 8)
                {
                    throw new InvalidDataException("bad header counts");
                }

                int[] indexCounts = new int[subCount];
                long totalIndices = 0;
                for (int i = 0; i < subCount; i++)
                {
                    uint c = br.ReadUInt32();
                    if (c % 3 != 0) throw new InvalidDataException("submesh index count not divisible by 3");
                    indexCounts[i] = (int)c;
                    totalIndices += c;
                }
                if (totalIndices != (long)triCount * 3)
                {
                    throw new InvalidDataException("index counts " + totalIndices + " != tris*3 " + ((long)triCount * 3));
                }

                string[] subKeys = new string[subCount];
                for (int i = 0; i < subCount; i++)
                {
                    int len = br.ReadByte();
                    subKeys[i] = Encoding.UTF8.GetString(br.ReadBytes(len));
                    if (!AtlasFiles.ContainsKey(subKeys[i]))
                    {
                        throw new InvalidDataException("unknown atlas key '" + subKeys[i] + "'");
                    }
                }

                var bones = new BoneDef[boneCount];
                var bindposes = new Matrix4x4[boneCount];
                var boneIndex = new Dictionary<string, int>(boneCount);
                for (int i = 0; i < boneCount; i++)
                {
                    int nameLen = br.ReadUInt16();
                    string name = Encoding.UTF8.GetString(br.ReadBytes(nameLen));
                    var b = new BoneDef();
                    b.Name = name;
                    b.Parent = br.ReadInt16();
                    b.LocalPos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    b.LocalRot = new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    b.LocalScale = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    var m = new Matrix4x4();
                    for (int r = 0; r < 4; r++)
                    {
                        m.SetRow(r, new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()));
                    }
                    b.Bindpose = m;
                    bindposes[i] = m;
                    if (b.Parent >= i) throw new InvalidDataException("bone parent not topologically ordered at " + i);
                    if (boneIndex.ContainsKey(name)) throw new InvalidDataException("duplicate bone name " + name);
                    boneIndex[name] = i;
                    bones[i] = b;
                }

                var verts = new Vector3[vertCount];
                var normals = new Vector3[vertCount];
                var uvs = new Vector2[vertCount];
                var colors = new Color32[vertCount];
                var weights = new BoneWeight[vertCount];
                for (int i = 0; i < vertCount; i++) verts[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                for (int i = 0; i < vertCount; i++) normals[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                for (int i = 0; i < vertCount; i++) uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                for (int i = 0; i < vertCount; i++)
                {
                    int b0 = br.ReadUInt16();
                    int b1 = br.ReadUInt16();
                    int b2 = br.ReadUInt16();
                    int b3 = br.ReadUInt16();
                    if (b0 >= boneCount || b1 >= boneCount || b2 >= boneCount || b3 >= boneCount)
                    {
                        throw new InvalidDataException("bone index out of range at vertex " + i);
                    }
                    var w = new BoneWeight();
                    w.boneIndex0 = b0; w.boneIndex1 = b1; w.boneIndex2 = b2; w.boneIndex3 = b3;
                    weights[i] = w;
                    colors[i] = new Color32(255, 255, 255, 255);
                }
                for (int i = 0; i < vertCount; i++)
                {
                    var w = weights[i];
                    w.weight0 = br.ReadSingle();
                    w.weight1 = br.ReadSingle();
                    w.weight2 = br.ReadSingle();
                    w.weight3 = br.ReadSingle();
                    weights[i] = w;
                }
                int idxCount = (int)totalIndices;
                var allIndices = new int[idxCount];
                int maxIndex = -1;
                for (int i = 0; i < idxCount; i++)
                {
                    uint v = br.ReadUInt32();
                    if (v >= (uint)vertCount) throw new InvalidDataException("index out of range at " + i);
                    allIndices[i] = (int)v;
                    if ((int)v > maxIndex) maxIndex = (int)v;
                }
                if (ms.Position != ms.Length)
                {
                    throw new InvalidDataException("trailing bytes in " + path + ": pos=" + ms.Position + " len=" + ms.Length);
                }

                // rest-relative axis helper data: inv(parent rest world rotation)
                var restWorld = new Matrix4x4[boneCount];
                for (int i = 0; i < boneCount; i++) restWorld[i] = bindposes[i].inverse;
                for (int i = 0; i < boneCount; i++)
                {
                    Quaternion parentRot = bones[i].Parent >= 0 ? restWorld[bones[i].Parent].rotation : Quaternion.identity;
                    bones[i].InvParentRestRot = Quaternion.Inverse(parentRot);
                }

                // mesh
                var mesh = new Mesh();
                mesh.name = "EllenFullBody";
                mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetColors(colors);
                mesh.boneWeights = weights;
                mesh.bindposes = bindposes;
                mesh.subMeshCount = subCount;
                int off = 0;
                for (int s = 0; s < subCount; s++)
                {
                    int c = indexCounts[s];
                    var tri = new int[c];
                    Array.Copy(allIndices, off, tri, 0, c);
                    off += c;
                    mesh.SetTriangles(tri, s, false, 0);
                }
                mesh.RecalculateBounds();

                // materials + textures
                var materials = new Material[subCount];
                var textures = new Texture2D[subCount];
                for (int s = 0; s < subCount; s++)
                {
                    string key = subKeys[s];
                    string pngPath = Path.Combine(assetDir, AtlasFiles[key]);
                    if (!File.Exists(pngPath)) throw new FileNotFoundException("Missing Ellen atlas texture", pngPath);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false);
                    if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(pngPath), false))
                    {
                        throw new InvalidDataException("ImageConversion.LoadImage failed for " + pngPath);
                    }
                    tex.name = "ellen_" + key;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.filterMode = FilterMode.Trilinear;
                    tex.anisoLevel = 4;
                    tex.Apply(true, true);
                    textures[s] = tex;

                    var mat = new Material(baseMaterial);
                    mat.name = "EllenBody_" + key;
                    if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
                    if (mat.HasProperty("_VertexColors")) mat.SetFloat("_VertexColors", 1f);
                    if (mat.HasProperty("_CullMode")) mat.SetFloat("_CullMode", 2f);
                    if (mat.HasProperty("_Opacity")) mat.SetFloat("_Opacity", 1f);
                    if (mat.HasProperty("_Fog")) mat.SetFloat("_Fog", 0f);
                    mat.renderQueue = baseMaterial.renderQueue;
                    materials[s] = mat;
                }

                var data = new FullBodyData();
                data.Mesh = mesh;
                data.Materials = materials;
                data.Textures = textures;
                data.Bones = bones;
                data.SubmeshKeys = subKeys;
                data.SubmeshIndexCounts = indexCounts;
                data.BoneIndex = boneIndex;
                data.VertexCount = vertCount;
                data.TriangleCount = triCount;
                data.SourcePath = path;

                Plugin.Log.LogInfo("FullBodyLoader: loaded " + path + " (" + bytes.Length + " bytes): verts=" + vertCount
                    + " tris=" + triCount + " bones=" + boneCount + " submeshes=" + subCount
                    + " maxIndex=" + maxIndex);
                for (int s = 0; s < subCount; s++)
                {
                    Plugin.Log.LogInfo("FullBodyLoader: submesh " + s + " atlas=" + subKeys[s] + " tris=" + (indexCounts[s] / 3)
                        + " texture=" + textures[s].name + " " + textures[s].width + "x" + textures[s].height
                        + " material=" + materials[s].name + " shader=" + (materials[s].shader != null ? materials[s].shader.name : "null")
                        + " base=" + baseMaterial.name + " queue=" + materials[s].renderQueue);
                }
                return data;
            }
        }
    }
}
