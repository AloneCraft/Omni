using System;
using Omni.Streaming;

namespace Omni.Moon{
    /// <summary>Moon/OldMoon の最初の描画前に実色 root の取得だけを要求する。</summary>
    internal sealed class MoonInitialColorInterest:IDisposable{
        private readonly StreamingHost host;
        private IInterestWriter writer;
        private bool geometryRequested;

        internal MoonInitialColorInterest(StreamingHost host){
            this.host=host??throw new ArgumentNullException(nameof(host));
            this.writer=host.CreateInterest();
            this.Declare();
        }

        internal void RecordGeometryRequest(){this.geometryRequested=true;}

        // 描画側の要求と全 root の実 Resident が揃うまで関心を維持する。
        internal bool Update(){
            if(this.writer==null){return true;}
            bool ready=this.geometryRequested;
            for(int face=0;face<MoonDefinition.FaceCount&&ready;face++){
                StreamKey key=StreamKey.Root(MoonDefinition.AlbedoLayer,face);
                ready=this.host.GetState(in key)==PayloadState.Resident;
            }
            if(ready){this.Dispose();return true;}
            this.Declare();
            return false;
        }

        private void Declare(){
            this.writer.Begin();
            for(int face=0;face<MoonDefinition.FaceCount;face++){
                StreamKey key=StreamKey.Root(MoonDefinition.AlbedoLayer,face);
                this.writer.Want(in key,1f);
            }
            this.writer.End();
        }

        public void Dispose(){this.writer?.Dispose();this.writer=null;}
    }
}
