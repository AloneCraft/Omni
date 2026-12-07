using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 参照索引を同じ切替の中で使い回してよい条件（<see cref="OmniMaterialShaderSwitchService.CanReuseReferenceIndex"/>）を固定します。
    /// 切替の外の索引や、書込みが1回でも起きた後の索引は、必ず作り直します。
    /// </summary>
    [TestFixture]
    public sealed class OmniReferenceIndexReuseTests
    {
        [TestCase("key", "key", 3, 3, true, 7L, 7L, true)]
        [TestCase(null, "key", 3, 3, true, 7L, 7L, false)]
        [TestCase("key", "other", 3, 3, true, 7L, 7L, false)]
        [TestCase("key", "key", 3, 4, true, 7L, 7L, false)]
        [TestCase("key", "key", 3, 3, false, 7L, 7L, false)]
        [TestCase("key", "key", 3, 3, true, 7L, 8L, false)]
        public void ReuseOnlyWithinTheSameSwitchBeforeAnyWrite(
            string cachedKey, string key, int cachedSession, int session, bool active,
            long cachedStamp, long stamp, bool expected)
        {
            Assert.That(
                OmniMaterialShaderSwitchService.CanReuseReferenceIndex(
                    cachedKey, key, cachedSession, session, active, cachedStamp, stamp),
                Is.EqualTo(expected));
        }
    }
}
