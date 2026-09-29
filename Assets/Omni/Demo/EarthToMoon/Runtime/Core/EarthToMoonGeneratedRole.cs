using UnityEngine;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoonSceneBuilderの差分生成対象を識別します。未登録のユーザーオブジェクトは更新しません。</summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonGeneratedRole:MonoBehaviour{
        [SerializeField]private string m_Id;
        public string Id=>this.m_Id;
        public void Configure(string id){this.m_Id=id;}
    }
}
