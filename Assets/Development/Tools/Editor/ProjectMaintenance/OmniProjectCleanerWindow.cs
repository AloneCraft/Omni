using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Development.ProjectMaintenance{
    /// <summary>
    /// Omni導入前の状態へ戻すデバッグ用クリーンの画面です。確認結果を表示するまで実行できません。
    /// </summary>
    internal sealed class OmniProjectCleanerWindow:EditorWindow{
        private Toggle m_DeleteGenerated;
        private Toggle m_DeleteCaches;
        private Toggle m_DeleteLogs;
        private Toggle m_DeleteTestResults;
        private Toggle m_Relaunch;
        private TextField m_ReportText;
        private Button m_Execute;
        private OmniProjectCleanReport m_Report;

        [MenuItem("Window/Omni Development/Debug/Clean Project to Pre-Omni State…")]
        private static void Open(){
            GetWindow<OmniProjectCleanerWindow>(true,"Omni Project Clean");
        }

        private void CreateGUI(){
            VisualElement root=this.rootVisualElement;
            root.style.paddingLeft=8;
            root.style.paddingRight=8;
            root.style.paddingTop=8;
            root.Add(new HelpBox(
                "Omni導入前の状態を再現します。OmniがMaterialとURPへ加えた変更を戻してからEditorを終了し、"+
                "終了後に選んだフォルダを削除します。GUIDの対応表も消えるため、作り直したRadial資産のGUIDは変わります。"+
                "実行前に現状をコミットしてください。",HelpBoxMessageType.Warning));
            this.m_DeleteGenerated=this.AddToggle(root,"Omniの生成物を削除（Assets/Radial、ProjectSettings/Omni）",true);
            this.m_DeleteCaches=this.AddToggle(root,"キャッシュを削除（Library、Temp、obj、csproj／sln／slnx）",true);
            this.m_DeleteLogs=this.AddToggle(root,"Logsを削除",false);
            this.m_DeleteTestResults=this.AddToggle(root,"TestResults（検証の証跡）を削除",false);
            this.m_Relaunch=this.AddToggle(root,"終了後にUnityを再起動",true);
            root.Add(new Button(this.Refresh){text="確認"});
            this.m_ReportText=new TextField{multiline=true,isReadOnly=true};
            this.m_ReportText.style.flexGrow=1;
            this.m_ReportText.style.minHeight=240;
            var scroll=new ScrollView();
            scroll.style.flexGrow=1;
            scroll.Add(this.m_ReportText);
            root.Add(scroll);
            this.m_Execute=new Button(this.Execute){text="実行（Editorを終了します）"};
            this.m_Execute.SetEnabled(false);
            root.Add(this.m_Execute);
        }

        private Toggle AddToggle(VisualElement root,string label,bool value){
            var toggle=new Toggle(label){value=value};
            // 選択を変えたら、確認をやり直すまで実行できないようにします。
            toggle.RegisterValueChangedCallback(_=>this.Invalidate());
            root.Add(toggle);
            return toggle;
        }

        private OmniProjectCleanOptions Options=>new OmniProjectCleanOptions(
            this.m_DeleteGenerated.value,this.m_DeleteCaches.value,this.m_DeleteLogs.value,
            this.m_DeleteTestResults.value,this.m_Relaunch.value);

        private void Invalidate(){
            this.m_Report=null;
            this.m_Execute.SetEnabled(false);
        }

        private void Refresh(){
            this.m_Report=OmniProjectCleaner.CreateReport(this.Options);
            this.m_ReportText.value=Describe(this.m_Report);
            this.m_Execute.SetEnabled(this.m_Report.Blockers.Count==0);
        }

        private void Execute(){
            if(this.m_Report==null){
                return;
            }
            var targets=new StringBuilder();
            foreach(string target in this.m_Report.Targets){
                targets.AppendLine(target);
            }
            bool confirmed=EditorUtility.DisplayDialog(
                "Omni Project Clean",
                "Materialを"+this.m_Report.MaterialsToRevert+"件戻し、URPの設定を戻してからEditorを終了し、"+
                "次を削除します。\n\n"+targets+"\n参照が切れる資産: "+this.m_Report.BrokenReferences.Count+"件",
                "実行","キャンセル");
            if(!confirmed){
                return;
            }
            if(!OmniProjectCleaner.TryExecute(this.Options,out string message)){
                EditorUtility.DisplayDialog("Omni Project Clean","中止しました。\n\n"+message,"OK");
                this.Invalidate();
            }
        }

        private static string Describe(OmniProjectCleanReport report){
            var text=new StringBuilder();
            if(report.Blockers.Count>0){
                text.AppendLine("■ 実行できない理由");
                foreach(string blocker in report.Blockers){
                    text.AppendLine("  "+blocker);
                }
                text.AppendLine();
            }
            text.AppendLine("■ 元に戻すもの");
            text.AppendLine("  Material: "+report.MaterialsToRevert+"件");
            string urp="Omniへ接続済み（標準へ戻す）";
            if(!report.CameraMotionVectorsInstalled){
                urp="Omniへ接続されていない（変更なし）";
            }
            text.AppendLine("  URP Camera MotionVectors: "+urp);
            text.AppendLine();
            text.AppendLine("■ Editor終了後に削除するもの（"+report.TargetFiles+"ファイル、"+
                (report.TargetBytes/(1024f*1024f)).ToString("F1")+" MB）");
            foreach(string target in report.Targets){
                text.AppendLine("  "+target);
            }
            text.AppendLine();
            text.AppendLine("■ 参照が切れる資産（Assets/RadialのGUIDを参照）: "+report.BrokenReferences.Count+"件");
            foreach(string reference in report.BrokenReferences){
                text.AppendLine("  "+reference);
            }
            return text.ToString();
        }
    }
}
