using System;
using Omni.Localization;
using Omni.Celestial;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// SaturnデモのMacroリングと土星本体の共有Meshを生成します。
    /// <para>
    /// Mesh頂点は実メートルではなく「土星直径=1」のローカル比で保持します。Sceneの
    /// <c>Saturn Body</c>が表示時に倍率を持つため、巨大なfloat座標をMeshへ焼かずに
    /// 共有天体カタログとリング定義から同じ見た目を再生成できます。
    /// </para>
    /// </summary>
    public static class SaturnMacroMeshBuilder{
        internal const string MeshFolder=SaturnAssetUtility.RootFolder+"/Meshes";
        internal const string BodySpherePath=MeshFolder+"/SaturnBodySphere_192x96.asset";
        internal const string MacroRingPath=MeshFolder+"/SaturnMacroRing_384x12.asset";

        private const int BodyLongitudeSegments=192;
        private const int BodyLatitudeSegments=96;
        private const int RingAngularSegments=384;
        private const int RingWidthSegments=12;

        /// <summary>
        /// Scene Builderが使う全Meshを生成します。既存Assetは中身だけ置き換え、GUIDを保ちます。
        /// </summary>
        /// <param name="definitions">共有天体カタログとリングAuthoringを含むDefinition Asset群。</param>
        internal static void BuildAll(SaturnDefinitionAssets definitions){
            if(definitions.DemoDefinition==null||definitions.RingDefinition==null||definitions.CelestialCatalog==null){
                throw new ArgumentException(OmniL10n.Tr("The Definition Asset required for Saturn Mesh generation is not set."),nameof(definitions));
            }

            if(!definitions.CelestialCatalog.TryCreateSnapshot(out CelestialCatalogSnapshot catalog,out CelestialCatalogValidationResult validation)){
                throw new InvalidOperationException(OmniL10n.Tr("The shared CelestialCatalogAsset is invalid: {0}",validation.ToDisplayString()));
            }

            if(!catalog.TryGet(definitions.DemoDefinition.SaturnBodyKey,out CelestialBodySnapshot saturn)){
                throw new InvalidOperationException(OmniL10n.Tr("The shared CelestialCatalogAsset is missing Saturn."));
            }

            if(!saturn.Physical.DiameterMeters.TryToFloat(out float diameterMeters)||diameterMeters<=0.0f){
                throw new InvalidOperationException(OmniL10n.Tr("Could not convert the Saturn diameter to a finite float."));
            }

            SaturnRingDefinitionAsset ring=definitions.RingDefinition;
            SaturnAssetUtility.EnsureFolder(MeshFolder);
            SaturnAssetUtility.SaveMeshKeepingGuid(CreateUvSphere("SaturnBodySphere_192x96",BodyLongitudeSegments,BodyLatitudeSegments),BodySpherePath);
            SaturnAssetUtility.SaveMeshKeepingGuid(CreateMacroRingMesh("SaturnMacroRing_384x12",ring.InnerRadiusMeters,ring.OuterRadiusMeters,diameterMeters,RingAngularSegments,RingWidthSegments),MacroRingPath);
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Macroリングの両面アヌラスMeshを生成します。
        /// </summary>
        /// <param name="name">生成Mesh名。</param>
        /// <param name="innerRadiusMeters">実リング内縁半径（m）。</param>
        /// <param name="outerRadiusMeters">実リング外縁半径（m）。</param>
        /// <param name="saturnDiameterMeters">共有カタログの土星直径（m）。</param>
        /// <param name="angularSegments">円周分割数。3以上。</param>
        /// <param name="widthSegments">半径方向分割数。1以上。</param>
        /// <returns>土星直径=1のローカル座標系に正規化した両面Mesh。</returns>
        public static Mesh CreateMacroRingMesh(string name,double innerRadiusMeters,double outerRadiusMeters,double saturnDiameterMeters,int angularSegments,int widthSegments){
            if(!IsFinitePositive(innerRadiusMeters)||!IsFinitePositive(outerRadiusMeters)||outerRadiusMeters<=innerRadiusMeters){
                throw new ArgumentOutOfRangeException(nameof(innerRadiusMeters));
            }

            if(!IsFinitePositive(saturnDiameterMeters)){
                throw new ArgumentOutOfRangeException(nameof(saturnDiameterMeters));
            }

            if(angularSegments<3||widthSegments<1){
                throw new ArgumentOutOfRangeException(nameof(angularSegments));
            }

            float innerRadius=(float)(innerRadiusMeters/saturnDiameterMeters);
            float outerRadius=(float)(outerRadiusMeters/saturnDiameterMeters);
            if(float.IsNaN(innerRadius)||float.IsInfinity(innerRadius)||float.IsNaN(outerRadius)||float.IsInfinity(outerRadius)||outerRadius<=innerRadius){
                throw new ArgumentException(OmniL10n.Tr("Could not convert the ring radius to a safe local ratio."));
            }

            int columns=angularSegments+1;
            int rows=widthSegments+1;
            int oneSideVertexCount=columns*rows;
            int vertexCount=oneSideVertexCount*2;
            var vertices=new Vector3[vertexCount];
            var normals=new Vector3[vertexCount];
            var uvs=new Vector2[vertexCount];

            for(int side=0;side<2;side++){
                float normalSign=side==0?1.0f:-1.0f;
                for(int width=0;width<rows;width++){
                    float radialT=(float)width/widthSegments;
                    float radius=Mathf.Lerp(innerRadius,outerRadius,radialT);
                    for(int angular=0;angular<columns;angular++){
                        float angle=(float)angular/angularSegments*Mathf.PI*2.0f;
                        int index=side*oneSideVertexCount+width*columns+angular;
                        vertices[index]=new Vector3(Mathf.Cos(angle)*radius,0.0f,Mathf.Sin(angle)*radius);
                        normals[index]=new Vector3(0.0f,normalSign,0.0f);
                        uvs[index]=new Vector2(radialT,(float)angular/angularSegments);
                    }
                }
            }

            var triangles=new int[angularSegments*widthSegments*12];
            int triangleIndex=0;
            for(int side=0;side<2;side++){
                int offset=side*oneSideVertexCount;
                for(int width=0;width<widthSegments;width++){
                    for(int angular=0;angular<angularSegments;angular++){
                        int current=offset+width*columns+angular;
                        int next=current+columns;
                        if(side==0){
                            triangles[triangleIndex++]=current;
                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=next;
                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=next+1;
                            triangles[triangleIndex++]=next;
                        }else{
                            triangles[triangleIndex++]=current;
                            triangles[triangleIndex++]=next;
                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=next;
                            triangles[triangleIndex++]=next+1;
                        }
                    }
                }
            }

            var mesh=new Mesh{
                name=name,
                indexFormat=IndexFormat.UInt32,
                vertices=vertices,
                normals=normals,
                uv=uvs,
                triangles=triangles,
            };
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        /// <summary>
        /// 土星本体表示用の半径0.5のUV Sphereを作ります。Scene側のvisual scaleを4にすると
        /// 見た目の直径が4unitとなり、Macroリングとの比を保ったままカメラ検証できます。
        /// </summary>
        /// <param name="name">生成Mesh名。</param>
        /// <param name="longitudeSegments">経度分割数。3以上。</param>
        /// <param name="latitudeSegments">緯度分割数。2以上。</param>
        /// <returns>半径0.5のUV Sphere。</returns>
        internal static Mesh CreateUvSphere(string name,int longitudeSegments,int latitudeSegments){
            if(longitudeSegments<3||latitudeSegments<2){
                throw new ArgumentOutOfRangeException(nameof(longitudeSegments));
            }

            int columns=longitudeSegments+1;
            int rows=latitudeSegments+1;
            var vertices=new Vector3[columns*rows];
            var normals=new Vector3[vertices.Length];
            var uvs=new Vector2[vertices.Length];
            for(int latitudeIndex=0;latitudeIndex<rows;latitudeIndex++){
                float v=(float)latitudeIndex/latitudeSegments;
                float latitude=(v-0.5f)*Mathf.PI;
                float cosLatitude=Mathf.Cos(latitude);
                float sinLatitude=Mathf.Sin(latitude);
                for(int longitudeIndex=0;longitudeIndex<columns;longitudeIndex++){
                    float u=(float)longitudeIndex/longitudeSegments;
                    float longitude=u*Mathf.PI*2.0f;
                    Vector3 unit=new Vector3(cosLatitude*Mathf.Sin(longitude),sinLatitude,cosLatitude*Mathf.Cos(longitude));
                    int index=latitudeIndex*columns+longitudeIndex;
                    vertices[index]=unit*0.5f;
                    normals[index]=unit;
                    uvs[index]=new Vector2(1.0f-u,v);
                }
            }

            var triangles=new int[longitudeSegments*latitudeSegments*6];
            int triangleIndex=0;
            for(int latitudeIndex=0;latitudeIndex<latitudeSegments;latitudeIndex++){
                for(int longitudeIndex=0;longitudeIndex<longitudeSegments;longitudeIndex++){
                    int current=latitudeIndex*columns+longitudeIndex;
                    int next=current+columns;
                    triangles[triangleIndex++]=current;
                    triangles[triangleIndex++]=current+1;
                    triangles[triangleIndex++]=next;
                    triangles[triangleIndex++]=current+1;
                    triangles[triangleIndex++]=next+1;
                    triangles[triangleIndex++]=next;
                }
            }

            var mesh=new Mesh{
                name=name,
                indexFormat=IndexFormat.UInt32,
                vertices=vertices,
                normals=normals,
                uv=uvs,
                triangles=triangles,
            };
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        /// <summary>有限かつ正の実数だけを許可します。</summary>
        private static bool IsFinitePositive(double value){
            return !double.IsNaN(value)&&!double.IsInfinity(value)&&value>0.0;
        }
    }
}
