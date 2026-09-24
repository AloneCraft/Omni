using UnityEngine;

namespace Omni.EarthToMoon2{
    /// <summary>EarthToMoon2SceneBuilderの差分生成対象を識別します。未登録のユーザーオブジェクトは更新しません。</summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoon2GeneratedRole:MonoBehaviour{
        [SerializeField]private string m_Id;
        public string Id=>this.m_Id;
        public void Configure(string id){this.m_Id=id;}
    }
}
