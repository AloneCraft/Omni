using System.Diagnostics;

namespace Omni.Logical
{
    /// <summary>
    /// Logical数学の呼び出し契約を、EditorとDevelopment Buildでだけ検査します。
    /// 違反はアサーションログ（<c>LogType.Assert</c>）として出すだけで例外は投げず、
    /// 呼び出し元の制御フローと戻り値は変えません（検査の無い構成と同じ結果を返します）。
    /// <c>UNITY_ASSERTIONS</c>が定義されない構成（リリース）では、<see cref="ConditionalAttribute"/>により
    /// 呼び出し箇所ごとコンパイラが除去するので、引数の評価を含めて実行時の費用はありません。
    /// </summary>
    internal static class LogicalAssert
    {
        /// <summary>
        /// 条件が偽ならアサーションログを出します。
        /// <c>UNITY_ASSERTIONS</c>が定義された構成（Editor、Development Build）でだけ呼び出しが残ります。
        /// Unityの外でこのソースをコンパイルし、かつ<c>UNITY_ASSERTIONS</c>を定義した場合は、
        /// UnityEngineのネイティブ実装が無いため<see cref="Trace"/>へ書きます（こちらも例外は投げません）。
        /// ただし<see cref="Trace.WriteLine(string)"/>自体が<c>Conditional("TRACE")</c>なので、<c>TRACE</c>が未定義なら
        /// <c>UNITY_ASSERTIONS</c>を定義しても何も出力されません（Unityの外で出力を見たいときは<c>TRACE</c>も定義します）。
        /// </summary>
        /// <param name="condition">契約として成り立つべき条件。</param>
        /// <param name="message">契約に反したときの説明。</param>
        [Conditional("UNITY_ASSERTIONS")]
        internal static void IsTrue(bool condition, string message)
        {
            if (condition)
            {
                return;
            }

#if UNITY_5_3_OR_NEWER
            global::UnityEngine.Debug.LogAssertion(message);
#else
            Trace.WriteLine("LogicalAssert: " + message);
#endif
        }
    }
}
