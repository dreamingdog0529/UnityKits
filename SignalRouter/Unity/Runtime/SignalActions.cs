namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Standard action names and argument keys used by SignalRouter commands.
    /// </summary>
    public static class SignalActions
    {
        /// <summary>
        /// Action name for invoking a control such as a button.
        /// </summary>
        public const string Invoke = "invoke";

        /// <summary>
        /// Action name for assigning a value to a control.
        /// </summary>
        public const string SetValue = "set-value";

        /// <summary>
        /// Action name for closing a control or dialog.
        /// </summary>
        public const string Close = "close";

        /// <summary>
        /// Standard argument key for <see cref="SetValue"/> commands.
        /// </summary>
        public const string ValueArgument = "value";
    }
}
