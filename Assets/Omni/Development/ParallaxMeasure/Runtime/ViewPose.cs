using System;
using UnityEngine;

namespace ParallaxMeasure{
    /// <summary>
    /// 測定用の視点。目を (lateral, eyeHeight, 0) に置き、地面の点 (0, 0, lookDistance) を中心に見る。
    /// 画素の番号は ReadPixels の並び(y = 0 が下の行)、画素の中心で光線を作る。シェーダーの Analytic パスと同じ式。
    /// </summary>
    [Serializable]
    public struct ViewPose{
        public Vector3 position;
        public Vector3 forward;
        public Vector3 up;
        public float verticalFovDegrees;
        public int width;
        public int height;

        public float TanHalfFov=>Mathf.Tan(verticalFovDegrees*0.5f*Mathf.Deg2Rad);
        public float Aspect=>(float)width/height;
        public Vector3 Right=>Vector3.Cross(up,forward).normalized;
        /// <summary>1画素の角度(rad、画面中央付近)。</summary>
        public float PixelAngle=>2f*TanHalfFov/height;

        public static ViewPose Looking(float eyeHeight,float lateral,float lookDistance,float verticalFovDegrees,int width,int height){
            Vector3 eye=new Vector3(lateral,eyeHeight,0f);
            Vector3 target=new Vector3(0f,0f,lookDistance);
            Vector3 forward=(target-eye).normalized;
            Vector3 right=Vector3.Cross(Vector3.up,forward).normalized;
            return new ViewPose{position=eye,forward=forward,up=Vector3.Cross(forward,right).normalized,verticalFovDegrees=verticalFovDegrees,width=width,height=height};
        }

        /// <summary>向きを保ったまま、目だけを x へ動かした視点。</summary>
        public ViewPose WithLateral(float lateral){
            var copy=this;
            copy.position=new Vector3(lateral,position.y,position.z);
            return copy;
        }

        /// <summary>画素 (x, y) の中心を通る光線の向き(単位ベクトル)。</summary>
        public Vector3 PixelDirection(int x,int y){
            float nx=(x+0.5f)/width*2f-1f;
            float ny=(y+0.5f)/height*2f-1f;
            float t=TanHalfFov;
            return (forward+Right*(nx*t*Aspect)+up*(ny*t)).normalized;
        }

        /// <summary>画素 (x, y) の光線が y = planeY の面と交わる点と、目からの距離。面が目の上、または光線が上向きなら false。</summary>
        public bool GroundHit(int x,int y,float planeY,out Vector3 point,out float distance){
            Vector3 d=PixelDirection(x,y);
            point=default;distance=0f;
            if(d.y>-1e-6f){return false;}
            distance=(planeY-position.y)/d.y;
            if(distance<=0f){return false;}
            point=position+d*distance;
            return true;
        }

        /// <summary>世界の点が映る画素の位置(中心が整数)。camera の後ろなら false。</summary>
        public bool Project(Vector3 world,out float px,out float py){
            Vector3 local=world-position;
            float z=Vector3.Dot(local,forward);
            px=py=0f;
            if(z<=1e-6f){return false;}
            float t=TanHalfFov;
            float nx=Vector3.Dot(local,Right)/(z*t*Aspect);
            float ny=Vector3.Dot(local,up)/(z*t);
            px=(nx+1f)*0.5f*width-0.5f;
            py=(ny+1f)*0.5f*height-0.5f;
            return true;
        }
    }
}
