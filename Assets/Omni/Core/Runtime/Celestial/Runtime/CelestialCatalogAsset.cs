using System;
using UnityEngine;

namespace Omni.Celestial{
    /// <summary>
    /// 天体の物理定数を保持する唯一のAuthoring Source of Truthです。
    /// <para>
    /// SaturnやGalaxyのPrefab・Scene・描画用データは半径、質量、軌道を複製してはなりません。
    /// 起動時には必ず<see cref="TryCreateSnapshot"/>で検証済みの
    /// <see cref="CelestialCatalogSnapshot"/>へ変換してから利用してください。
    /// </para>
    /// </summary>
    [CreateAssetMenu(fileName="CelestialCatalog",menuName="Omni/Celestial/Catalog")]
    public sealed class CelestialCatalogAsset:ScriptableObject{
        [SerializeField]private int m_Revision=1;
        [SerializeField]private CelestialBodyAuthoring[] m_Bodies=new CelestialBodyAuthoring[0];

        /// <summary>内容を意図して更新したときに増やすAuthoring改訂番号です。</summary>
        public int Revision{
            get{
                return this.m_Revision;
            }
        }

        /// <summary>
        /// 現在のAuthoring内容を検証済み不変Snapshotへ変換します。
        /// </summary>
        /// <param name="snapshot">成功時のSnapshot。失敗時はnull。</param>
        /// <param name="validation">全検証エラー。</param>
        /// <returns>全入力が有効な場合はtrue。</returns>
        public bool TryCreateSnapshot(out CelestialCatalogSnapshot snapshot,out CelestialCatalogValidationResult validation){
            return CelestialCatalogSnapshot.TryCreate(this.m_Revision,this.m_Bodies,out snapshot,out validation);
        }

        /// <summary>
        /// 現在のAuthoring内容の検証だけを実行します。
        /// </summary>
        /// <returns>検証結果。</returns>
        public CelestialCatalogValidationResult Validate(){
            this.TryCreateSnapshot(out _,out CelestialCatalogValidationResult validation);
            return validation;
        }

        /// <summary>
        /// 現在の内容からSnapshotを作成し、失敗時は原因を含む例外を送出します。
        /// </summary>
        /// <returns>検証済み不変Snapshot。</returns>
        /// <exception cref="InvalidOperationException">Authoring内容が不正な場合。</exception>
        public CelestialCatalogSnapshot CreateSnapshotOrThrow(){
            if(this.TryCreateSnapshot(out CelestialCatalogSnapshot snapshot,out CelestialCatalogValidationResult validation)){
                return snapshot;
            }

            throw new InvalidOperationException(validation.ToDisplayString());
        }

#if UNITY_EDITOR
        /// <summary>
        /// BuilderとEditModeテストだけが使用する、Authoringレコードの原子的な差し替え口です。
        /// 入力配列と各レコードを複製するため、呼び出し後の外部変更はAssetに影響しません。
        /// </summary>
        /// <param name="revision">新しい改訂番号。</param>
        /// <param name="bodies">差し替える天体レコード。</param>
        public void ConfigureForEditor(int revision,CelestialBodyAuthoring[] bodies){
            this.m_Revision=revision;
            if(bodies==null){
                this.m_Bodies=new CelestialBodyAuthoring[0];
                return;
            }

            this.m_Bodies=new CelestialBodyAuthoring[bodies.Length];
            for(int i=0;i<bodies.Length;i++){
                this.m_Bodies[i]=bodies[i]==null?null:bodies[i].Clone();
            }
        }
#endif
    }
}
