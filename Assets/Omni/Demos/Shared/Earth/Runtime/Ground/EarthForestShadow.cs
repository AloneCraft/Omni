using UnityEngine;

namespace Omni.Earth{
    /// <summary>
    /// 森の木(手続きの木を 1 本ずつ置く形)の影。区画ごとに、木 1 本 = 四角形 1 つを 1 つのメッシュへまとめ、EarthTreeShadow.shader で地面に落とす
    /// (円錐の木の区画の影 <c>EarthGroundScatterModel.AddTreeShadow</c> と同じ頂点の形。影の形は太陽の向きからシェーダーが決める)。
    /// 森の形では区画のメッシュが無く、木は影を落としていなかった。地面を一様に暗くするだけでは、木と影の位置が合わず、日なたと日陰の模様が無かった(2026-11-22)。
    /// 高さと樹冠の半径は、描く木のメッシュの外接箱から求める(推測の表を使わない)。
    /// </summary>
    public static class EarthForestShadow{
        /// <summary>樹冠の半径 = 外接箱の横の半幅 × この値(外接箱は枝先まで含むので、影の濃い所は少し内側)。</summary>
        public const float CrownFromBounds=0.8f;
        private static readonly Vector3[] Corners={new Vector3(0,-1,0),new Vector3(0,1,0),new Vector3(1,1,0),new Vector3(1,-1,0)};

        /// <summary>木 1 本の影を足す。foot: 足元(区画の局所座標)、treeMesh: 描く木のメッシュ(物体空間、原点は足元)、scale: 木の大きさ。</summary>
        public static void Add(EarthGroundScatterModel.MeshData data,Vector3 foot,Mesh treeMesh,float scale){
            Bounds bounds=treeMesh.bounds;
            float height=Mathf.Max(0,bounds.max.y)*scale;
            float crown=Mathf.Max(bounds.extents.x,bounds.extents.z)*scale*CrownFromBounds;
            if(!(height>0.5f)||!(crown>0.05f)){return;}
            var attribute=new Vector4(foot.x,foot.y,foot.z,height*0.5f);
            // 色調の 2 番目 = 2 は木の影の印(EarthTreeShadow.shader が樹冠の下端から始め、先を細くする)
            var tone=new Vector2(crown,2);
            int start=data.Positions.Count;
            foreach(Vector3 corner in Corners){
                data.Positions.Add(foot);data.Normals.Add(corner);data.Rock.Add(attribute);data.Tone.Add(tone);
            }
            data.Indices.Add(start);data.Indices.Add(start+1);data.Indices.Add(start+2);
            data.Indices.Add(start);data.Indices.Add(start+2);data.Indices.Add(start+3);
            data.RockCount++;
            // 影は木の高さの 4 倍まで伸びる(頂点は足元に重なっているので、外接箱をシェーダーが広げる分だけ広げる)
            data.BoundsPadding=Mathf.Max(data.BoundsPadding,height*4);
        }
    }
}
