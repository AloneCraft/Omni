using UnityEngine;

namespace Omni.Asteria{
    /// <summary>AsteriaSceneBuilder の差分生成対象を識別します。役割 ID を持たないユーザーのオブジェクトは更新しません。</summary>
    [DisallowMultipleComponent]
    public sealed class AsteriaGeneratedRole:MonoBehaviour{
        [SerializeField]private string m_Id;
        public string Id=>this.m_Id;
        public void Configure(string id){this.m_Id=id;}
    }
}
