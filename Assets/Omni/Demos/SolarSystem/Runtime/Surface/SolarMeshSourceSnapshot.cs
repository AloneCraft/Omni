using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.SolarSystem.Surface{
    /// <summary>実Meshの一回限りのコピー。in-place変更の検出には呼出側のrevision通知が必要。</summary>
    internal sealed class SolarMeshSourceSnapshot:IDisposable{
        readonly SolarSystemBody body;readonly MeshFilter filter;readonly MeshRenderer renderer;readonly Mesh mesh;readonly Transform parent;
        readonly L.Vector3 scale;readonly string identity;readonly long generation;readonly SolarMeshGroundSession session;readonly int vertexCount,subMeshCount,indexCount;readonly ulong sceneHandle;readonly Bounds bounds;bool disposed;
        SolarMeshSourceSnapshot(SolarSystemBody body,MeshFilter filter,MeshRenderer renderer,Mesh mesh,L.Vector3 scale,string identity,long generation,SolarMeshGroundSession session,int indexCount){this.indexCount=indexCount;this.body=body;this.filter=filter;this.renderer=renderer;this.mesh=mesh;this.parent=body.transform.parent;this.scale=scale;this.identity=identity;this.generation=generation;this.session=session;this.vertexCount=mesh.vertexCount;this.subMeshCount=mesh.subMeshCount;this.bounds=mesh.bounds;this.sceneHandle=body.gameObject.scene.handle.GetRawData();}
        internal static SolarMeshSourceSnapshot Create(SolarSystemBody body,long generation){
            if(body==null||!SolarBodies.HasRealShape(body.Body)||body.Pose==null||generation<=0)throw new ArgumentException("Invalid body or generation.");
            var filter=body.GetComponent<MeshFilter>();var renderer=body.GetComponent<MeshRenderer>();var mesh=filter!=null?filter.sharedMesh:null;
            if(mesh==null||renderer==null||!mesh.isReadable)throw new InvalidOperationException("Source mesh unavailable or not readable.");
            var scale=body.Pose.LocalScale;if(!scale.Equals(SolarSystemBody.DiameterScale(body.Body)))throw new InvalidOperationException("Logical scale mismatch.");
            var size=SolarSystemMath.Read(scale);if(!size.IsFinite||size.X<=0||size.Y<=0||size.Z<=0)throw new InvalidOperationException("Invalid logical scale.");
            Vector3[] source=mesh.vertices;var positions=new Double3[source.Length];for(int i=0;i<source.Length;i++)positions[i]=new Double3(source[i].x,source[i].y,source[i].z);
            var indices=new List<int>();for(int sub=0;sub<mesh.subMeshCount;sub++){if(mesh.GetTopology(sub)!=MeshTopology.Triangles)throw new InvalidOperationException("Non-triangle mesh.");indices.AddRange(mesh.GetTriangles(sub,true));}
            string digest;
            using(var bytes=new MemoryStream())using(var writer=new BinaryWriter(bytes)){
                foreach(var v in source){writer.Write(v.x);writer.Write(v.y);writer.Write(v.z);}
                foreach(var index in indices)writer.Write(index);writer.Flush();bytes.Position=0;
                using(var sha=SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            }
            string identity=body.gameObject.scene.handle+":"+body.GetEntityId()+":"+renderer.GetEntityId()+":"+mesh.GetEntityId()+":"+digest;
            var session=new SolarMeshGroundSession(body.Body,identity,generation,positions,indices.ToArray(),size);
            return new SolarMeshSourceSnapshot(body,filter,renderer,mesh,scale,identity,generation,session,indices.Count);
        }
        internal static bool TryBoundsUpper(SolarSystemBody body,out double radius){
            radius=0;if(body==null||!SolarBodies.HasRealShape(body.Body)||body.Pose==null||!body.gameObject.scene.IsValid())return false;
            var filter=body.GetComponent<MeshFilter>();var renderer=body.GetComponent<MeshRenderer>();var mesh=filter!=null?filter.sharedMesh:null;
            if(mesh==null||renderer==null||!body.Pose.LocalScale.Equals(SolarSystemBody.DiameterScale(body.Body)))return false;
            var scale=SolarSystemMath.Read(body.Pose.LocalScale);var bounds=mesh.bounds;
            double x=Math.Max(Math.Abs(bounds.min.x),Math.Abs(bounds.max.x))*scale.X;
            double y=Math.Max(Math.Abs(bounds.min.y),Math.Abs(bounds.max.y))*scale.Y;
            double z=Math.Max(Math.Abs(bounds.min.z),Math.Abs(bounds.max.z))*scale.Z;
            double sum=x+y+z;if(!scale.IsFinite||!(scale.X>0&&scale.Y>0&&scale.Z>0)||!(sum>0)||!double.IsFinite(sum))return false;
            // Conservative outward rounding covers the finite positive component products and additions.
            for(int i=0;i<6;i++)sum=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(sum)+1);
            if(!double.IsFinite(sum))return false;radius=sum;return true;
        }
        internal bool IsCurrent(long revision)=>!this.disposed&&revision==this.generation&&this.body!=null&&this.body.gameObject.scene.IsValid()&&this.body.gameObject.scene.handle.GetRawData()==this.sceneHandle&&this.mesh!=null&&this.mesh.vertexCount==this.vertexCount&&this.mesh.subMeshCount==this.subMeshCount&&this.mesh.bounds.Equals(this.bounds)&&this.body.Pose!=null&&this.body.Body==this.session.Body&&this.body.transform.parent==this.parent&&this.filter!=null&&this.body.GetComponent<MeshFilter>()==this.filter&&this.filter.sharedMesh==this.mesh&&this.renderer!=null&&this.body.GetComponent<MeshRenderer>()==this.renderer&&this.body.Pose.LocalScale.Equals(this.scale)&&this.scale.Equals(SolarSystemBody.DiameterScale(this.body.Body));
        internal string Identity=>this.identity;
        internal long Generation=>this.generation;
        internal int VertexCount=>this.vertexCount;
        internal int IndexCount=>this.indexCount;
        internal string Scale=>this.scale.ToString();
        internal MeshGroundResult Sample(long revision,Double3 direction,out double radius){radius=0;return this.IsCurrent(revision)?this.session.Sample(this.identity,this.generation,direction,out radius):MeshGroundResult.Unavailable;}
        internal bool TryUpperBound(long revision,out double radius){radius=0;if(!this.IsCurrent(revision))return false;radius=this.session.ConservativeUpperBoundMeters;return true;}
        public void Dispose(){if(this.disposed)return;this.disposed=true;this.session.Dispose();}
    }
}
