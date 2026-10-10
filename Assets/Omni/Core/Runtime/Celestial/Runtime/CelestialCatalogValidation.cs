using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Text;

namespace Omni.Celestial{
    /// <summary>
    /// 天体カタログを不変Snapshotへ変換する前に検出した不正値の種別です。
    /// </summary>
    public enum CelestialCatalogValidationCode{
        /// <summary>不正値がありません。</summary>
        None=0,

        /// <summary>カタログ改訂番号が1未満です。</summary>
        InvalidRevision,

        /// <summary>天体レコードがありません。</summary>
        EmptyCatalog,

        /// <summary>天体レコード自体がnullです。</summary>
        NullBody,

        /// <summary>天体キーが空、または正規化されていません。</summary>
        InvalidKey,

        /// <summary>天体キーが重複しています。</summary>
        DuplicateKey,

        /// <summary>表示名が空、または正規化されていません。</summary>
        InvalidDisplayName,

        /// <summary>直径の数値表現を解析できません。</summary>
        InvalidDiameter,

        /// <summary>直径が正ではありません。</summary>
        NonPositiveDiameter,

        /// <summary>質量の数値表現を解析できません。</summary>
        InvalidMass,

        /// <summary>質量が正ではありません。</summary>
        NonPositiveMass,

        /// <summary>自転軸傾斜角の数値表現を解析できません。</summary>
        InvalidAxialTilt,

        /// <summary>軌道中心天体キーが空、または正規化されていません。</summary>
        InvalidOrbitCenter,

        /// <summary>軌道中心天体がカタログ内に存在しません。</summary>
        UnknownOrbitCenter,

        /// <summary>天体自身を軌道中心に指定しています。</summary>
        SelfOrbitCenter,

        /// <summary>軌道長半径の数値表現を解析できません。</summary>
        InvalidSemiMajorAxis,

        /// <summary>軌道長半径が正ではありません。</summary>
        NonPositiveSemiMajorAxis,

        /// <summary>軌道周期の数値表現を解析できません。</summary>
        InvalidOrbitalPeriod,

        /// <summary>軌道周期が正ではありません。</summary>
        NonPositiveOrbitalPeriod,

        /// <summary>離心率の数値表現を解析できません。</summary>
        InvalidEccentricity,

        /// <summary>離心率が0以上1未満ではありません。</summary>
        EccentricityOutOfRange,

        /// <summary>軌道傾斜角の数値表現を解析できません。</summary>
        InvalidOrbitalInclination
    }

    /// <summary>
    /// 1件のカタログ検証エラーです。<see cref="BodyIndex"/>が-1の場合はカタログ全体のエラーです。
    /// </summary>
    public readonly struct CelestialCatalogValidationIssue{
        /// <summary>失敗したレコードのAuthoring配列上の添字。全体エラーでは-1です。</summary>
        public readonly int BodyIndex;

        /// <summary>失敗したレコードのキー。キー自体が不正な場合は空文字です。</summary>
        public readonly string BodyKey;

        /// <summary>エラー種別です。</summary>
        public readonly CelestialCatalogValidationCode Code;

        /// <summary>人間が読める原因説明です。</summary>
        public readonly string Message;

        /// <summary>
        /// 検証エラーを構築します。
        /// </summary>
        /// <param name="bodyIndex">Authoring配列上の添字。全体エラーでは-1。</param>
        /// <param name="bodyKey">対象の天体キー。</param>
        /// <param name="code">エラー種別。</param>
        /// <param name="message">原因説明。</param>
        public CelestialCatalogValidationIssue(int bodyIndex,string bodyKey,CelestialCatalogValidationCode code,string message){
            this.BodyIndex=bodyIndex;
            this.BodyKey=bodyKey??string.Empty;
            this.Code=code;
            this.Message=message??string.Empty;
        }

        /// <inheritdoc/>
        public override string ToString(){
            string target=this.BodyIndex>=0?$"[{this.BodyIndex}:{this.BodyKey}]":"[catalog]";
            return $"{target} {this.Code}: {this.Message}";
        }
    }

    /// <summary>
    /// カタログ検証の不変結果です。エラー配列は外部から変更できません。
    /// </summary>
    public sealed class CelestialCatalogValidationResult{
        private readonly ReadOnlyCollection<CelestialCatalogValidationIssue> m_Issues;

        internal CelestialCatalogValidationResult(IList<CelestialCatalogValidationIssue> issues){
            int count=issues==null?0:issues.Count;
            var copied=new CelestialCatalogValidationIssue[count];
            for(int i=0;i<count;i++){
                copied[i]=issues[i];
            }

            this.m_Issues=Array.AsReadOnly(copied);
        }

        /// <summary>エラーがない場合はtrueです。</summary>
        public bool IsValid{
            get{
                return this.m_Issues.Count==0;
            }
        }

        /// <summary>検出したエラーの不変一覧です。</summary>
        public ReadOnlyCollection<CelestialCatalogValidationIssue> Issues{
            get{
                return this.m_Issues;
            }
        }

        /// <summary>
        /// 指定したエラー種別を含むかを返します。
        /// </summary>
        /// <param name="code">検索するエラー種別。</param>
        /// <returns>該当するエラーがある場合はtrue。</returns>
        public bool Contains(CelestialCatalogValidationCode code){
            for(int i=0;i<this.m_Issues.Count;i++){
                if(this.m_Issues[i].Code==code){
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// ログやテスト失敗メッセージに使える不変の表示文字列を返します。
        /// </summary>
        /// <returns>有効時は短い成功文、それ以外は全エラーを改行結合した文字列。</returns>
        public string ToDisplayString(){
            if(this.IsValid){
                return "天体カタログは有効です。";
            }

            var builder=new StringBuilder();
            for(int i=0;i<this.m_Issues.Count;i++){
                if(i>0){
                    builder.Append('\n');
                }

                builder.Append(this.m_Issues[i].ToString());
            }

            return builder.ToString();
        }
    }
}
