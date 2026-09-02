using System;
using NUnit.Framework;
using TMPro;
using UnityEngine;

namespace Omni.Galaxy.Tests{
    /// <summary>
    /// Caption切替がTextMeshProの遅延配列拡張を測定区間へ持ち込まないことを検証します。
    /// </summary>
    public sealed class GalaxyCaptionControllerTests{
        [Test,Category("Unit")]
        public void PrewarmForShow_RestoresVisibleTextAndMakesEveryShotAllocationFree(){
            GameObject root=null;
            Omni.Galaxy.GalaxyShowDefinition show=null;
            try{
                root=new GameObject(
                    "Galaxy Caption Test Canvas",
                    typeof(RectTransform),typeof(Canvas),typeof(CanvasGroup));
                root.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                CanvasGroup group=root.GetComponent<CanvasGroup>();
                TextMeshProUGUI title=CreateText(root.transform,"Title","before title");
                TextMeshProUGUI main=CreateText(root.transform,"Main","before main");
                TextMeshProUGUI sub=CreateText(root.transform,"Sub","before sub");
                var controller=root.AddComponent<GalaxyCaptionController>();
                controller.Configure(group,title,group,main,sub,group);

                show=ScriptableObject.CreateInstance<Omni.Galaxy.GalaxyShowDefinition>();
                show.Configure(
                    "Caption prewarm contract",
                    new[]{
                        CreateShot(
                            "SHORT TITLE",
                            "short main",
                            "short sub"),
                        CreateShot(
                            "A substantially longer title used by a later shot",
                            "A much longer main caption that must not resize during playback",
                            "A later subtitle with enough characters to grow every TMP backing array"),
                        CreateShot(
                            string.Empty,
                            "wide WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW",
                            "narrow iiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiiii"),
                    });

                controller.PrewarmForShow(show);

                Assert.AreEqual("before title",title.text);
                Assert.AreEqual("before main",main.text);
                Assert.AreEqual("before sub",sub.text);

                GalaxyShot[] shots=show.Shots;
                for(int index=0;index<shots.Length;index++){
                    GalaxyShot shot=shots[index];
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    controller.Apply(in shot,1.0f);
                    title.ForceMeshUpdate(true,true);
                    main.ForceMeshUpdate(true,true);
                    sub.ForceMeshUpdate(true,true);
                    long allocated=GC.GetAllocatedBytesForCurrentThread()-before;

                    Assert.AreEqual(
                        0L,allocated,
                        $"事前確保後のshot {index}でTextMeshProが{allocated} bytes確保しました。");
                }
            }finally{
                if(show!=null){ UnityEngine.Object.DestroyImmediate(show); }
                if(root!=null){ UnityEngine.Object.DestroyImmediate(root); }
            }
        }

        private static TextMeshProUGUI CreateText(
            Transform parent,string name,string initialText){
            var gameObject=new GameObject(
                name,typeof(RectTransform),typeof(CanvasRenderer),typeof(TextMeshProUGUI));
            gameObject.transform.SetParent(parent,false);
            var text=gameObject.GetComponent<TextMeshProUGUI>();
            text.font=TMP_Settings.defaultFontAsset;
            text.rectTransform.sizeDelta=new Vector2(1800.0f,220.0f);
            text.text=initialText;
            text.ForceMeshUpdate(true,true);
            return text;
        }

        private static GalaxyShot CreateShot(
            string title,string main,string sub){
            return new GalaxyShot{
                DurationSeconds=1.0,
                TitleText=title,
                CaptionMain=main,
                CaptionSub=sub,
            };
        }
    }
}
