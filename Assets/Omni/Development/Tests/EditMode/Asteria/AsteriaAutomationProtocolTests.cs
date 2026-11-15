using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Asteria.Editor;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// Asteria の自動化（Temp/Asteria の要求と応答）の約束: 要求の番号を応答に付けて返すこと、番号の無い古い形式も受け付けること、
    /// close が未保存の Scene の変更を黙って捨てないこと。共有の Editor の Scene には触れない（close は空の Scene にする処理を差し替える）。
    /// </summary>
    public sealed class AsteriaAutomationProtocolTests{
        [Test]
        public void NumberedRequestReturnsTheCommandAndTheNumber(){
            string command=AsteriaAutomation.ParseRequest("request-id=0123abcd\nstatus\n",out string requestId);
            Assert.That(command,Is.EqualTo("status"));
            Assert.That(requestId,Is.EqualTo("0123abcd"));
        }

        [Test]
        public void NumberedRequestWithWindowsNewlineIsAccepted(){
            string command=AsteriaAutomation.ParseRequest("request-id=0123abcd\r\nview:1:2:3\r\n",out string requestId);
            Assert.That(command,Is.EqualTo("view:1:2:3"));
            Assert.That(requestId,Is.EqualTo("0123abcd"));
        }

        [Test]
        public void LegacyRequestWithoutNumberIsStillAccepted(){
            // 古い形式（Set-Content の BOM は File.ReadAllText が外し、末尾の改行は Trim で落ちる）
            string command=AsteriaAutomation.ParseRequest("status\r\n",out string requestId);
            Assert.That(command,Is.EqualTo("status"));
            Assert.That(requestId,Is.Null);
        }

        [Test]
        public void MalformedRequestNumberIsRejected(){
            Assert.Throws<FormatException>(()=>AsteriaAutomation.ParseRequest("request-id=\nstatus",out _));
            Assert.Throws<FormatException>(()=>AsteriaAutomation.ParseRequest("request-id=a b\nstatus",out _));
            Assert.Throws<FormatException>(()=>AsteriaAutomation.ParseRequest("request-id="+new string('a',65)+"\nstatus",out _));
        }

        [Test]
        public void ResponseEchoesTheRequestNumberOnTheFirstLine(){
            Assert.That(AsteriaAutomation.FormatResponse("0123abcd","OK\nclosed"),Is.EqualTo("request-id=0123abcd\nOK\nclosed"));
        }

        [Test]
        public void LegacyResponseHasNoNumberLine(){
            // 番号なしの要求への応答は今までどおり OK / ERROR から始まる（古い呼び出し側の StartsWith('OK') を壊さない）
            Assert.That(AsteriaAutomation.FormatResponse(null,"OK\nclosed"),Is.EqualTo("OK\nclosed"));
        }

        [Test]
        public void CloseRefusesWhenASceneHasUnsavedChanges(){
            bool opened=false;
            var error=Assert.Throws<InvalidOperationException>(()=>AsteriaAutomation.Close(new List<string>{"Assets/Work.unity","(untitled)"},()=>opened=true));
            Assert.That(opened,Is.False,"未保存の変更があるのに空の Scene にした（変更が捨てられる）");
            StringAssert.Contains("Assets/Work.unity",error.Message);
            StringAssert.Contains("(untitled)",error.Message);
        }

        [Test]
        public void CloseOpensTheEmptySceneWhenNothingIsUnsaved(){
            bool opened=false;
            AsteriaAutomation.Close(new List<string>(),()=>opened=true);
            Assert.That(opened,Is.True);
        }
    }
}
