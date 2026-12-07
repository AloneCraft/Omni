namespace Omni.CosmicScale{
    /// <summary>
    /// まだ見た目を作っていない場面の進め役（星空と説明だけ）。場面の見た目は DevelopmentDocs/Plans/CosmicEventsDesign.md の順に 1 つずつ作り、
    /// 撮影で確かめてから専用の進め役へ置き換えます。
    /// </summary>
    public sealed class CosmicEventPlaceholderStage:CosmicEventStage{
        public override void ApplyEvent(CosmicEventContext context){}
    }
}
