using System;
using Omni.SolarSystem.Ephemeris;
using VirtualGeometry.World;
using UnityEngine;

namespace Omni.SolarSystem.Surface{
    public enum SolarSurfaceSessionStart{Started,Pending,Failed}
    public sealed partial class SolarSurfaceController:ISolarSurfacePrewarm{
        private readonly SolarSurfacePrewarm m_Prewarm=new SolarSurfacePrewarm();
        private SolarSurfaceLoadConfiguration m_PrewarmConfiguration;
        private IPlanetHeightProvider m_PreparedHeights;
        private Omni.Streaming.PreloadHandle m_PrewarmInterest;
        public bool PrewarmEnabled{get;set;}=true;
        public string PrewarmCacheRoot{get;set;}
        public SolarSurfacePrewarm Prewarm=>this.m_Prewarm;
        public void SelectPrewarm(SolarBody? body){
            if(!Application.isPlaying)return;
            if(!this.PrewarmEnabled||SolarSystemDirector.FindArgumentValue("solar-prewarm=",Environment.GetCommandLineArgs(),Application.absoluteURL)=="off"||!body.HasValue||
                !this.TryDefinition(body.Value,out var definition)||this.m_Definition?.Body==body.Value){this.CancelPrewarm();return;}
            var config=SolarSurfaceStreaming.CaptureLocal(definition,this.PrewarmCacheRoot);
            if(config==null){this.CancelPrewarm();return;}
            if(this.m_PrewarmConfiguration?.Identity==config.Identity&&this.m_Prewarm.State!=SolarPrewarmState.Cancelled&&this.m_Prewarm.State!=SolarPrewarmState.Failed)return;
            // 地球は、デモ共通の高さの供給元があれば、事前準備(別スレッド)もそれを使う(資産のバイトはここで読み済み)
            if(definition.Body==SolarBody.Earth){this.EnsureEarthFactory();}
            byte[] earth=definition.Body==SolarBody.Earth&&definition.LocalTerrain?this.m_EarthHeights?.bytes:null;
            this.m_PrewarmConfiguration=config;this.m_Prewarm.Request(config,earth);
        }
        public void SetPrewarmArrival(SolarBody body,Double3 localDirection){this.SelectPrewarm(body);this.m_Prewarm.SetArrivalDirection(localDirection);}
        public void CancelPrewarm(){this.m_PrewarmConfiguration=null;this.m_Prewarm.Cancel();}
        private SolarPrewarmTake TakePrewarm(SolarSurfaceDefinition definition,out SolarPreparedSurface prepared){
            prepared=null;if(this.m_PrewarmConfiguration==null)return SolarPrewarmTake.Unavailable;
            var actual=SolarSurfaceStreaming.CaptureLocal(definition,this.PrewarmCacheRoot);
            if(actual==null||actual.Identity!=this.m_PrewarmConfiguration.Identity){this.CancelPrewarm();return SolarPrewarmTake.Unavailable;}
            var state=this.m_Prewarm.TryTake(actual,out prepared);
            if(state==SolarPrewarmTake.Failed){Debug.LogWarning("[SolarPrewarm] "+definition.Body+": "+this.m_Prewarm.Failure+"; using normal surface start.");this.m_PrewarmConfiguration=null;}
            if(state==SolarPrewarmTake.Transferred)this.m_PrewarmConfiguration=null;
            return state;
        }
    }
}
