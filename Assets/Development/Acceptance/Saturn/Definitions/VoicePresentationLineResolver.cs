using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// 台本キューと話者プロフィールの上書き行を合成し、再生・字幕・検証で同じ結果を使うための解決器です。
    /// </summary>
    public static class VoicePresentationLineResolver{
        /// <summary>
        /// プロフィールに同じキューIDの行があれば優先し、なければ台本キューの既定値を返します。
        /// </summary>
        /// <param name="profile">差し替え可能な話者プロフィール。</param>
        /// <param name="cue">時刻・既定値を持つ台本キュー。</param>
        /// <param name="generatedWavAssetId">解決した生成WAVの資産台帳ID。</param>
        /// <param name="subtitle">解決した字幕本文。</param>
        /// <param name="volume">解決した通信音量。</param>
        /// <param name="showPortrait">解決した立ち絵表示フラグ。</param>
        public static void Resolve(VoicePresentationProfileAsset profile,in SaturnVoiceCue cue,out string generatedWavAssetId,out string subtitle,out float volume,out bool showPortrait){
            generatedWavAssetId=cue.GeneratedWavAssetId;
            subtitle=cue.Subtitle;
            volume=cue.Volume;
            showPortrait=cue.ShowPortrait;
            if(profile==null||!profile.TryGetVoiceLine(cue.CueId,out VoicePresentationLine line)){
                return;
            }

            generatedWavAssetId=line.GeneratedWavAssetId;
            subtitle=line.Subtitle;
            volume=Mathf.Clamp01(line.Volume);
            showPortrait=line.ShowPortrait;
        }
    }
}
