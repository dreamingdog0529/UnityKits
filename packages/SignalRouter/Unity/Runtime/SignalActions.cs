namespace UnityKits.SignalRouter
{
    /// <summary>
    /// SignalRouter コマンドが使う標準のアクション名と引数キー
    /// </summary>
    public static class SignalActions
    {
        /// <summary>
        /// ボタンのようなコントロールを呼び出すためのアクション名
        /// </summary>
        public const string Invoke = "invoke";

        /// <summary>
        /// コントロールに値を割り当てるためのアクション名
        /// </summary>
        public const string SetValue = "set-value";

        /// <summary>
        /// コントロールまたはダイアログを閉じるためのアクション名
        /// </summary>
        public const string Close = "close";

        /// <summary>
        /// <see cref="SetValue"/> コマンドの標準の引数キー
        /// </summary>
        public const string ValueArgument = "value";
    }
}
