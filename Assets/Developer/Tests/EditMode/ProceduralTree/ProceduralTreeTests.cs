using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.ProceduralTree.Tests{
    /// <summary>
    /// 手続きの木: 同じパラメーターと種で同じ木になること、種で形が変わること、値が有限で木の大きさに収まること、
    /// 揺れの値とボーンの重みが正しい範囲にあること、メッシュと絵が作れること。
    /// </summary>
    public sealed class ProceduralTreeTests{
        private ProceduralTreeSpecies species;

        [SetUp]
        public void SetUp(){this.species=ScriptableObject.CreateInstance<ProceduralTreeSpecies>();}

        [TearDown]
        public void TearDown(){Object.DestroyImmediate(this.species);}

        [Test]
        public void SameSeed_GivesTheSameTree_AndOtherSeedsDiffer(){
            ProceduralTreeMeshData a=ProceduralTreeGenerator.Generate(this.species,7);
            ProceduralTreeMeshData b=ProceduralTreeGenerator.Generate(this.species,7);
            ProceduralTreeMeshData c=ProceduralTreeGenerator.Generate(this.species,8);
            Assert.That(b.Positions,Is.EqualTo(a.Positions));
            Assert.That(b.SprayIndices,Is.EqualTo(a.SprayIndices));
            Assert.That(c.Positions,Is.Not.EqualTo(a.Positions));
        }

        [Test]
        public void Tree_IsFinite_AndFitsItsSize(){
            ProceduralTreeMeshData data=ProceduralTreeGenerator.Generate(this.species,3);
            Assert.That(data.BranchCount,Is.GreaterThan(50));
            Assert.That(data.SprayCount,Is.GreaterThan(200));
            float reach=this.species.bottomBranchLength*1.3f+this.species.sprayHalfWidth*2+this.species.trunkBaseRadius*this.species.rootFlare;
            int n=data.Positions.Count;
            foreach(var list in new IList<Vector4>[]{data.WindAnchor,data.WindParams,data.BoneWeights,data.Tangents}){Assert.That(list.Count,Is.EqualTo(n));}
            Assert.That(data.Normals.Count,Is.EqualTo(n));
            Assert.That(data.Uv.Count,Is.EqualTo(n));
            for(int i=0;i<n;i++){
                Vector3 p=data.Positions[i];
                Assert.That(float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z),Is.True);
                Assert.That(p.y,Is.InRange(-0.5f,this.species.height*1.05f));
                Assert.That(new Vector2(p.x,p.z).magnitude,Is.LessThan(reach));
                Assert.That(data.Normals[i].magnitude,Is.EqualTo(1).Within(1e-3f));
                Vector4 w=data.WindParams[i];
                Assert.That(w.x,Is.InRange(0f,1f));Assert.That(w.y,Is.InRange(0f,1f));Assert.That(w.z,Is.InRange(0f,1f));Assert.That(w.w,Is.InRange(0f,1f));
                Vector4 bone=data.BoneWeights[i];
                Assert.That((int)bone.x,Is.InRange(0,data.Bones.Count-1));
                Assert.That((int)bone.y,Is.InRange(0,data.Bones.Count-1));
                Assert.That(bone.z,Is.InRange(0f,1f));
            }
            foreach(int index in data.BarkIndices){Assert.That(index,Is.InRange(0,n-1));}
            foreach(int index in data.SprayIndices){Assert.That(index,Is.InRange(0,n-1));}
            Assert.That(data.BarkIndices.Count%3,Is.EqualTo(0));
            Assert.That(data.SprayIndices.Count%3,Is.EqualTo(0));
        }

        // 樹冠の奥の深さ(UV3.w): 樹冠の中の幹は奥(深い)、樹冠の外側の小枝は浅い。
        // (葉の陰の近似。樹冠の中の幹が外側と同じ明るさで見えて目立った)
        [Test]
        public void CrownDepth_IsDeepAtTheTrunkInsideTheCrown_AndShallowOutside(){
            ProceduralTreeMeshData data=ProceduralTreeGenerator.Generate(this.species,3);
            float crownStart=this.species.height*this.species.crownBase;
            float insideTrunk=0,insideCount=0;
            float outerSpray=0;
            var barkSet=new HashSet<int>(data.BarkIndices);
            for(int i=0;i<data.Positions.Count;i++){
                Vector3 p=data.Positions[i];
                float r=new Vector2(p.x,p.z).magnitude;
                if(barkSet.Contains(i)&&r<this.species.trunkBaseRadius*1.5f&&p.y>crownStart+2&&p.y<this.species.height*0.8f){
                    insideTrunk+=data.WindParams[i].w;insideCount++;
                }
            }
            foreach(int index in data.SprayIndices){outerSpray=Mathf.Max(outerSpray,1-data.WindParams[index].w);}
            Assert.That(insideCount,Is.GreaterThan(0));
            Assert.That(insideTrunk/insideCount,Is.GreaterThan(0.8f),"樹冠の中の幹は奥");
            Assert.That(outerSpray,Is.GreaterThan(0.99f),"いちばん外の小枝は外側(深さ 0)");
        }

        // ボーンは親が先に並び(親の番号 < 自分)、幹の節は高さの順。
        [Test]
        public void Bones_AreOrderedParentsFirst(){
            ProceduralTreeMeshData data=ProceduralTreeGenerator.Generate(this.species,5);
            Assert.That(data.Bones.Count,Is.GreaterThan(ProceduralTreeGenerator.TrunkBones));
            for(int i=0;i<data.Bones.Count;i++){
                Assert.That(data.Bones[i].Parent,Is.LessThan(i));
                if(i>0){Assert.That(data.Bones[i].Parent,Is.GreaterThanOrEqualTo(0));}
            }
            for(int k=1;k<ProceduralTreeGenerator.TrunkBones;k++){Assert.That(data.Bones[k].Position.y,Is.GreaterThan(data.Bones[k-1].Position.y));}
        }

        // 幹の表面の法線は外向き(三角形の巻き方と同じ向き)。
        [Test]
        public void Bark_FacesOutward(){
            ProceduralTreeMeshData data=ProceduralTreeGenerator.Generate(this.species,2);
            int checkedCount=0;
            for(int i=0;i<data.BarkIndices.Count;i+=3){
                Vector3 a=data.Positions[data.BarkIndices[i]],b=data.Positions[data.BarkIndices[i+1]],c=data.Positions[data.BarkIndices[i+2]];
                Vector3 face=Vector3.Cross(b-a,c-a);
                if(face.sqrMagnitude<1e-10f){continue;}
                Assert.That(Vector3.Dot(face.normalized,data.Normals[data.BarkIndices[i]]),Is.GreaterThan(0),"三角形 "+i/3);
                checkedCount++;
            }
            Assert.That(checkedCount,Is.GreaterThan(100));
        }

        [Test]
        public void Model_BuildsMeshMaterialsAndTextures(){
            using(ProceduralTreeModel model=ProceduralTreeModel.Create(this.species,1,true)){
                Assert.That(model.Mesh.subMeshCount,Is.EqualTo(2));
                Assert.That(model.Mesh.bindposes.Length,Is.EqualTo(model.Data.Bones.Count));
                Assert.That(model.Bark.shader.name,Is.EqualTo(ProceduralTreeModel.ShaderName));
                Assert.That(model.Spray.GetFloat("_Cutoff"),Is.GreaterThan(0));
                // 小枝の絵は、中心(茎)が不透明で、隅が透明
                Texture2D spray=model.Textures.SprayAlbedo;
                Assert.That(spray.GetPixel(spray.width/2,spray.height/2).a,Is.GreaterThan(0.5f));
                Assert.That(spray.GetPixel(1,spray.height-2).a,Is.LessThan(0.5f));
            }
        }
    }
}
