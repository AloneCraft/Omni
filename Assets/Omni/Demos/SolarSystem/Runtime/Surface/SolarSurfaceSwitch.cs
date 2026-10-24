using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Surface{
    /// <summary>地表の切替の段階。</summary>
    public enum SolarSurfaceState{
        /// <summary>地形なし(メッシュ球だけ)。</summary>
        Far,
        /// <summary>地形を準備中(地形を有効にし、メッシュ球を地面より内側へ縮めて両方描く。地形が届いた所は深度で地形が勝つ)。</summary>
        Warm,
        /// <summary>地形だけを描く(メッシュ球は描かない)。</summary>
        Near,
        /// <summary>地形をやめる 1 フレーム(メッシュ球を先に出してから地形を外す)。</summary>
        Cooling,
    }

    /// <summary>
    /// メッシュ球と VG の地形の切替(純粋な状態機械。EditMode テストで固定する)。地形を持つのは同時に 1 天体だけ(pool を 1 つだけ確保する)。
    /// 入力: 地形の候補の天体と、その地表からの高度(赤道半径に対する比)、地形の準備ができたか、照明の入力が有効か、比較中などで地形を止めるか。
    /// 地形が準備できるまで、または照明が無効な間は、メッシュ球を消さない(壊れた絵・もっともらしいが根拠のない照明を出さない)。
    /// </summary>
    public sealed class SolarSurfaceSwitch{
        /// <summary>地形の準備ができた状態が続くフレーム数。これを超えたらメッシュ球を消す。</summary>
        public const int ReadyFramesForNear=10;

        public readonly struct Input{
            public readonly SolarBody? Candidate;
            public readonly double AltitudeRadii;
            public readonly double WarmAltitudeRadii,CoolAltitudeRadii;
            public readonly bool TerrainReady,ShadingValid,Blocked;
            public Input(SolarBody? candidate,double altitudeRadii,double warmAltitudeRadii,double coolAltitudeRadii,bool terrainReady,bool shadingValid,bool blocked){
                this.Candidate=candidate;this.AltitudeRadii=altitudeRadii;this.WarmAltitudeRadii=warmAltitudeRadii;this.CoolAltitudeRadii=coolAltitudeRadii;
                this.TerrainReady=terrainReady;this.ShadingValid=shadingValid;this.Blocked=blocked;
            }
        }

        private int m_ReadyFrames;

        public SolarSurfaceState State{get;private set;}=SolarSurfaceState.Far;
        /// <summary>地形を持っている天体(Far では null)。</summary>
        public SolarBody? Body{get;private set;}
        /// <summary>地形(リグ)を有効にしておくか。</summary>
        public bool TerrainActive=>this.State!=SolarSurfaceState.Far;
        /// <summary>メッシュ球を描くか。</summary>
        public bool MeshVisible=>this.State!=SolarSurfaceState.Near;
        /// <summary>メッシュ球を地面より内側へ縮めるか(地形と一緒に描く間)。</summary>
        public bool MeshShrunk=>this.State!=SolarSurfaceState.Far;

        public void Step(in Input input){
            switch(this.State){
                case SolarSurfaceState.Far:
                    if(!input.Blocked&&input.Candidate.HasValue&&input.AltitudeRadii<input.WarmAltitudeRadii){
                        this.State=SolarSurfaceState.Warm;this.Body=input.Candidate;this.m_ReadyFrames=0;
                    }
                    break;
                case SolarSurfaceState.Warm:
                    if(this.ShouldLeave(in input)){this.State=SolarSurfaceState.Cooling;break;}
                    this.m_ReadyFrames=input.TerrainReady&&input.ShadingValid?this.m_ReadyFrames+1:0;
                    if(this.m_ReadyFrames>=ReadyFramesForNear){this.State=SolarSurfaceState.Near;}
                    break;
                case SolarSurfaceState.Near:
                    if(this.ShouldLeave(in input)){this.State=SolarSurfaceState.Cooling;break;}
                    // 照明が無効・地形が描けなくなったら、メッシュ球を戻して準備から待ち直す。
                    if(!input.ShadingValid||!input.TerrainReady){this.State=SolarSurfaceState.Warm;this.m_ReadyFrames=0;}
                    break;
                default:
                    this.State=SolarSurfaceState.Far;this.Body=null;this.m_ReadyFrames=0;
                    break;
            }
        }

        private bool ShouldLeave(in Input input){
            return input.Blocked||!input.Candidate.HasValue||input.Candidate.Value!=this.Body||input.AltitudeRadii>input.CoolAltitudeRadii;
        }

        /// <summary>直ちに Far へ戻す(地形の準備に失敗したときなど)。</summary>
        public void Reset(){this.State=SolarSurfaceState.Far;this.Body=null;this.m_ReadyFrames=0;}
    }
}
