using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace UnityKits.Localization.Godot
{
    /// <summary>
    /// Godot の <see cref="Control"/> へローカライズ済みテキストおよび言語別フォントを自動反映する拡張メソッドを提供します。
    /// </summary>
    /// <remarks>
    /// バインド時に対象 <see cref="Control"/> の <see cref="Node.AutoTranslateMode"/> を
    /// <see cref="Node.AutoTranslateModeEnum.Disabled"/> に設定して Godot 標準 <see cref="TranslationServer"/> との二重翻訳干渉を防ぎ、
    /// <see cref="Node.TreeExiting"/> シグナルおよび返却 <see cref="IDisposable"/> で確実に購読を解除します。
    /// </remarks>
    public static class GodotLocalizationExtensions
    {
        private static readonly StringName _defaultThemeFontName = new("font");

        /// <summary>
        /// 任意の <see cref="Control"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <typeparam name="TControl">対象の <see cref="Control"/> 型。</typeparam>
        /// <param name="control">バインド対象のコントロール。</param>
        /// <param name="localizer">テキスト解決とロケール変更通知を提供する <see cref="ILocalizer"/>。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="setter">解決済みテキストをコントロールへ反映するコールバック。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText<TControl>(
            this TControl control,
            ILocalizer localizer,
            TextKey key,
            Action<TControl, string> setter
        )
            where TControl : Control
        {
            ArgumentNullException.ThrowIfNull(control);
            ArgumentNullException.ThrowIfNull(localizer);
            ArgumentNullException.ThrowIfNull(setter);
            ValidateAlive(control);

            control.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            return new ControlLocalizationBinding<TControl>(control, localizer, (target, loc) =>
                setter(target, loc.Get(key))
            );
        }

        /// <summary>
        /// 任意の <see cref="Control"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <typeparam name="TControl">対象の <see cref="Control"/> 型。</typeparam>
        /// <param name="control">バインド対象のコントロール。</param>
        /// <param name="localizer">テキスト解決とロケール変更通知を提供する <see cref="ILocalizer"/>。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="setter">解決済みテキストをコントロールへ反映するコールバック。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText<TControl>(
            this TControl control,
            ILocalizer localizer,
            TextKey key,
            Action<TControl, string> setter,
            IReadOnlyDictionary<string, object?> args
        )
            where TControl : Control
        {
            ArgumentNullException.ThrowIfNull(control);
            ArgumentNullException.ThrowIfNull(localizer);
            ArgumentNullException.ThrowIfNull(setter);
            ArgumentNullException.ThrowIfNull(args);
            ValidateAlive(control);

            control.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            return new ControlLocalizationBinding<TControl>(control, localizer, (target, loc) =>
                setter(target, loc.Format(key, args))
            );
        }

        /// <summary>
        /// 任意の <see cref="Control"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <typeparam name="TControl">対象の <see cref="Control"/> 型。</typeparam>
        /// <param name="control">バインド対象のコントロール。</param>
        /// <param name="localizer">テキスト解決とロケール変更通知を提供する <see cref="ILocalizer"/>。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="setter">解決済みテキストをコントロールへ反映するコールバック。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText<TControl>(
            this TControl control,
            ILocalizer localizer,
            TextKey key,
            Action<TControl, string> setter,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        )
            where TControl : Control
        {
            ArgumentNullException.ThrowIfNull(control);
            ArgumentNullException.ThrowIfNull(localizer);
            ArgumentNullException.ThrowIfNull(setter);
            ArgumentNullException.ThrowIfNull(argsProvider);
            ValidateAlive(control);

            control.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            return new ControlLocalizationBinding<TControl>(control, localizer, (target, loc) =>
                setter(target, loc.Format(key, argsProvider() ?? TextArgs.Empty))
            );
        }

        /// <summary>
        /// <see cref="Label"/> の <see cref="Label.Text"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="label">バインド対象の <see cref="Label"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(this Label label, ILocalizer localizer, TextKey key) =>
            label.BindLocalizedText(localizer, key, static (target, text) => target.Text = text);

        /// <summary>
        /// <see cref="Label"/> の <see cref="Label.Text"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="label">バインド対象の <see cref="Label"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this Label label,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => label.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, args);

        /// <summary>
        /// <see cref="Label"/> の <see cref="Label.Text"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="label">バインド対象の <see cref="Label"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this Label label,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) => label.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, argsProvider);

        /// <summary>
        /// <see cref="Button"/> の <see cref="Button.Text"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="button">バインド対象の <see cref="Button"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(this Button button, ILocalizer localizer, TextKey key) =>
            button.BindLocalizedText(localizer, key, static (target, text) => target.Text = text);

        /// <summary>
        /// <see cref="Button"/> の <see cref="Button.Text"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="button">バインド対象の <see cref="Button"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this Button button,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => button.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, args);

        /// <summary>
        /// <see cref="Button"/> の <see cref="Button.Text"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="button">バインド対象の <see cref="Button"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this Button button,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) => button.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, argsProvider);

        /// <summary>
        /// <see cref="RichTextLabel"/> の <see cref="RichTextLabel.Text"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="richTextLabel">バインド対象の <see cref="RichTextLabel"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this RichTextLabel richTextLabel,
            ILocalizer localizer,
            TextKey key
        ) => richTextLabel.BindLocalizedText(localizer, key, static (target, text) => target.Text = text);

        /// <summary>
        /// <see cref="RichTextLabel"/> の <see cref="RichTextLabel.Text"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="richTextLabel">バインド対象の <see cref="RichTextLabel"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this RichTextLabel richTextLabel,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => richTextLabel.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, args);

        /// <summary>
        /// <see cref="RichTextLabel"/> の <see cref="RichTextLabel.Text"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="richTextLabel">バインド対象の <see cref="RichTextLabel"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this RichTextLabel richTextLabel,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) => richTextLabel.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, argsProvider);

        /// <summary>
        /// <see cref="LineEdit"/> の <see cref="LineEdit.Text"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="lineEdit">バインド対象の <see cref="LineEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(this LineEdit lineEdit, ILocalizer localizer, TextKey key) =>
            lineEdit.BindLocalizedText(localizer, key, static (target, text) => target.Text = text);

        /// <summary>
        /// <see cref="LineEdit"/> の <see cref="LineEdit.Text"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="lineEdit">バインド対象の <see cref="LineEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this LineEdit lineEdit,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => lineEdit.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, args);

        /// <summary>
        /// <see cref="LineEdit"/> の <see cref="LineEdit.Text"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="lineEdit">バインド対象の <see cref="LineEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this LineEdit lineEdit,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) => lineEdit.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, argsProvider);

        /// <summary>
        /// <see cref="LineEdit"/> の <see cref="LineEdit.PlaceholderText"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="lineEdit">バインド対象の <see cref="LineEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedPlaceholderText(
            this LineEdit lineEdit,
            ILocalizer localizer,
            TextKey key
        ) => lineEdit.BindLocalizedText(localizer, key, static (target, text) => target.PlaceholderText = text);

        /// <summary>
        /// <see cref="LineEdit"/> の <see cref="LineEdit.PlaceholderText"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="lineEdit">バインド対象の <see cref="LineEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedPlaceholderText(
            this LineEdit lineEdit,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => lineEdit.BindLocalizedText(localizer, key, static (target, text) => target.PlaceholderText = text, args);

        /// <summary>
        /// <see cref="LineEdit"/> の <see cref="LineEdit.PlaceholderText"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="lineEdit">バインド対象の <see cref="LineEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedPlaceholderText(
            this LineEdit lineEdit,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) =>
            lineEdit.BindLocalizedText(
                localizer,
                key,
                static (target, text) => target.PlaceholderText = text,
                argsProvider
            );

        /// <summary>
        /// <see cref="TextEdit"/> の <see cref="TextEdit.Text"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="textEdit">バインド対象の <see cref="TextEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(this TextEdit textEdit, ILocalizer localizer, TextKey key) =>
            textEdit.BindLocalizedText(localizer, key, static (target, text) => target.Text = text);

        /// <summary>
        /// <see cref="TextEdit"/> の <see cref="TextEdit.Text"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="textEdit">バインド対象の <see cref="TextEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this TextEdit textEdit,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => textEdit.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, args);

        /// <summary>
        /// <see cref="TextEdit"/> の <see cref="TextEdit.Text"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="textEdit">バインド対象の <see cref="TextEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this TextEdit textEdit,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) => textEdit.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, argsProvider);

        /// <summary>
        /// <see cref="TextEdit"/> の <see cref="TextEdit.PlaceholderText"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="textEdit">バインド対象の <see cref="TextEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedPlaceholderText(
            this TextEdit textEdit,
            ILocalizer localizer,
            TextKey key
        ) => textEdit.BindLocalizedText(localizer, key, static (target, text) => target.PlaceholderText = text);

        /// <summary>
        /// <see cref="TextEdit"/> の <see cref="TextEdit.PlaceholderText"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="textEdit">バインド対象の <see cref="TextEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedPlaceholderText(
            this TextEdit textEdit,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => textEdit.BindLocalizedText(localizer, key, static (target, text) => target.PlaceholderText = text, args);

        /// <summary>
        /// <see cref="TextEdit"/> の <see cref="TextEdit.PlaceholderText"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="textEdit">バインド対象の <see cref="TextEdit"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedPlaceholderText(
            this TextEdit textEdit,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) =>
            textEdit.BindLocalizedText(
                localizer,
                key,
                static (target, text) => target.PlaceholderText = text,
                argsProvider
            );

        /// <summary>
        /// <see cref="LinkButton"/> の <see cref="LinkButton.Text"/> に固定キーのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="linkButton">バインド対象の <see cref="LinkButton"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(this LinkButton linkButton, ILocalizer localizer, TextKey key) =>
            linkButton.BindLocalizedText(localizer, key, static (target, text) => target.Text = text);

        /// <summary>
        /// <see cref="LinkButton"/> の <see cref="LinkButton.Text"/> に固定引数付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="linkButton">バインド対象の <see cref="LinkButton"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="args">ICU フォーマットへ渡す引数辞書。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this LinkButton linkButton,
            ILocalizer localizer,
            TextKey key,
            IReadOnlyDictionary<string, object?> args
        ) => linkButton.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, args);

        /// <summary>
        /// <see cref="LinkButton"/> の <see cref="LinkButton.Text"/> に動的引数プロバイダ付きのローカライズテキストをバインドします。
        /// </summary>
        /// <param name="linkButton">バインド対象の <see cref="LinkButton"/>。</param>
        /// <param name="localizer">ローカライザ。</param>
        /// <param name="key">解決する <see cref="TextKey"/>。</param>
        /// <param name="argsProvider">更新時に ICU フォーマット引数を生成するプロバイダ。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedText(
            this LinkButton linkButton,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider
        ) => linkButton.BindLocalizedText(localizer, key, static (target, text) => target.Text = text, argsProvider);

        /// <summary>
        /// <see cref="Control"/> に現在ロケール対応フォントをバインドし、<see cref="Control.AddThemeFontOverride"/> / <see cref="Control.RemoveThemeFontOverride"/> で自動切替・解除します。
        /// </summary>
        /// <param name="control">バインド対象のコントロール。</param>
        /// <param name="localizer">フォント ID 解決とロケール変更通知を提供する <see cref="ILocalizer"/>。</param>
        /// <param name="fontRegistry">フォント ID から <see cref="Font"/> を解決するレジストリ。</param>
        /// <param name="themeFontName">上書きするテーマフォント名。省略時は <c>"font"</c> を使用します（<see cref="RichTextLabel"/> では <c>"normal_font"</c> 等を指定可能）。</param>
        /// <returns>バインドを明示解除するための <see cref="IDisposable"/>。</returns>
        public static IDisposable BindLocalizedFont(
            this Control control,
            ILocalizer localizer,
            GodotFontRegistry fontRegistry,
            StringName? themeFontName = null
        )
        {
            ArgumentNullException.ThrowIfNull(control);
            ArgumentNullException.ThrowIfNull(localizer);
            ArgumentNullException.ThrowIfNull(fontRegistry);
            ValidateAlive(control);

            var resolvedThemeFontName = themeFontName ?? _defaultThemeFontName;
            return new ControlLocalizationBinding<Control>(
                control,
                localizer,
                (target, loc) => ApplyFontOverride(target, loc, fontRegistry, resolvedThemeFontName),
                onDispose: target => target.RemoveThemeFontOverride(resolvedThemeFontName)
            );
        }

        private static void ApplyFontOverride(
            Control control,
            ILocalizer localizer,
            GodotFontRegistry fontRegistry,
            StringName themeFontName
        )
        {
            if (
                localizer.TryGetFontId(out var resolvedFontId)
                && fontRegistry.TryGetFont(resolvedFontId, out var font)
                && font is not null
            )
            {
                control.AddThemeFontOverride(themeFontName, font);
            }
            else
            {
                control.RemoveThemeFontOverride(themeFontName);
            }
        }

        private static void ValidateAlive(Control control)
        {
            ObjectDisposedException.ThrowIf(!IsAlive(control), control);
        }

        private static bool IsAlive(Control? control) =>
            control is not null && GodotObject.IsInstanceValid(control) && !control.IsQueuedForDeletion();

        private sealed class ControlLocalizationBinding<TControl> : IDisposable
            where TControl : Control
        {
            private TControl? _control;
            private ILocalizer? _localizer;
            private Action<TControl, ILocalizer>? _apply;
            private Action<TControl>? _onDispose;
            private int _disposed;

            public ControlLocalizationBinding(
                TControl control,
                ILocalizer localizer,
                Action<TControl, ILocalizer> apply,
                Action<TControl>? onDispose = null
            )
            {
                _control = control;
                _localizer = localizer;
                _apply = apply;
                _onDispose = onDispose;

                control.TreeExiting += OnTreeExiting;
                localizer.LocaleChanged += OnLocaleChanged;

                try
                {
                    apply(control, localizer);
                }
                catch
                {
                    DisposeCore(invokeOnDispose: false);
                    throw;
                }
            }

            public void Dispose()
            {
                DisposeCore(invokeOnDispose: true);
            }

            private void OnTreeExiting()
            {
                DisposeCore(invokeOnDispose: false);
            }

            private void OnLocaleChanged(LocaleCode _)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                var control = _control;
                var localizer = _localizer;
                var apply = _apply;
                if (control is null || localizer is null || apply is null || !IsAlive(control))
                {
                    DisposeCore(invokeOnDispose: false);
                    return;
                }

                apply(control, localizer);
            }

            private void DisposeCore(bool invokeOnDispose)
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                var control = Interlocked.Exchange(ref _control, null);
                var localizer = Interlocked.Exchange(ref _localizer, null);
                Interlocked.Exchange(ref _apply, null);
                var onDispose = Interlocked.Exchange(ref _onDispose, null);

                if (localizer is not null)
                {
                    localizer.LocaleChanged -= OnLocaleChanged;
                }

                if (control is not null && GodotObject.IsInstanceValid(control))
                {
                    control.TreeExiting -= OnTreeExiting;
                    if (invokeOnDispose && !control.IsQueuedForDeletion())
                    {
                        onDispose?.Invoke(control);
                    }
                }
            }
        }
    }
}
