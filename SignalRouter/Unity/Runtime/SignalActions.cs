namespace UnityKits.SignalRouter
{
    /// <summary>
    /// SignalRouter コマンドが使う標準のアクション名と引数キーを表す。
    /// </summary>
    public static class SignalActions
    {
        /// <summary>
        /// ボタンのようなコントロールを呼び出すためのアクション名を表す。
        /// </summary>
        public const string Invoke = "invoke";

        /// <summary>
        /// コントロールに値を割り当てるためのアクション名を表す。
        /// </summary>
        public const string SetValue = "set-value";

        /// <summary>
        /// コントロールまたはダイアログを閉じるためのアクション名を表す。
        /// </summary>
        public const string Close = "close";

        /// <summary>
        /// <see cref="SetValue"/> コマンドの標準の引数キーを表す。
        /// </summary>
        public const string ValueArgument = "value";
    }
}
