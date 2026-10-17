using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 並列のテキスト読込（<see cref="OmniParallelFileReader"/>）が、結果の順序と読めなかった資産の扱いを
    /// 逐次の読込と同じに保つことを固定します。
    /// </summary>
    [TestFixture]
    public sealed class OmniParallelFileReaderTests
    {
        private string m_Folder;

        [SetUp]
        public void CreateFolder()
        {
            m_Folder = Path.Combine(Path.GetTempPath(), "omni-reader-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_Folder);
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(m_Folder))
                Directory.Delete(m_Folder, true);
        }

        [Test]
        public void ReadAllReturnsTheTextsInTheRequestedOrder()
        {
            var paths = new List<string>();
            for (int index = 0; index < 32; index++)
            {
                string path = Path.Combine(m_Folder, index.ToString("00") + ".txt");
                File.WriteAllText(path, "text-" + index, Encoding.UTF8);
                paths.Add(path);
            }

            // 入力の順序を逆にしても、結果は入力と同じ順序でなければならない。
            paths.Reverse();

            OmniParallelFileReader.ReadAll(paths, out string[] texts, out Exception[] errors);

            Assert.That(errors.All(error => error == null), Is.True);
            for (int index = 0; index < paths.Count; index++)
                Assert.That(texts[index], Is.EqualTo("text-" + (31 - index)), paths[index]);
        }

        [Test]
        public void ReadAllReportsAMissingFileWithoutFailingTheOthers()
        {
            string present = Path.Combine(m_Folder, "present.txt");
            string missing = Path.Combine(m_Folder, "missing.txt");
            File.WriteAllText(present, "ok", Encoding.UTF8);

            OmniParallelFileReader.ReadAll(new List<string> { present, missing }, out string[] texts, out Exception[] errors);

            Assert.That(texts[0], Is.EqualTo("ok"));
            Assert.That(errors[0], Is.Null);
            Assert.That(texts[1], Is.Null, "読めなかった資産は null のまま、呼び出し側が主スレッドで読み直す");
            Assert.That(errors[1], Is.InstanceOf<IOException>());
        }

        [Test]
        public void ReadAllAcceptsAnEmptyList()
        {
            OmniParallelFileReader.ReadAll(new List<string>(), out string[] texts, out Exception[] errors);

            Assert.That(texts, Is.Empty);
            Assert.That(errors, Is.Empty);
        }
    }
}
