using System;

namespace UnityKits.Localization.Godot
{
    /// <summary>
    /// <see cref="LocalizationBuilder"/> に Godot 向け JSON テーブルローダーを構成するための拡張メソッドを提供します。
    /// </summary>
    public static class GodotLocalizationBuilderExtensions
    {
        /// <summary>
        /// 単一の Godot パス（<c>res://</c> または <c>user://</c>）から JSON ローカライズテーブルを読み込むよう構成します。
        /// </summary>
        /// <param name="builder">構成対象の <see cref="LocalizationBuilder"/>。</param>
        /// <param name="basePath">JSON テーブルを探索する <c>res://</c> または <c>user://</c> ベースパス。</param>
        /// <returns>メソッドチェーン用の <see cref="LocalizationBuilder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="basePath"/> が不正なスキームまたはパストラバーサルを含む場合。</exception>
        public static LocalizationBuilder WithGodotJsonFiles(this LocalizationBuilder builder, string basePath)
        {
            ArgumentNullException.ThrowIfNull(builder);
            return builder.WithLoader(new GodotJsonTextTableLoader(basePath));
        }

        /// <summary>
        /// 優先順位付きの複数 Godot パス（例: <c>user://</c> 優先 → <c>res://</c> フォールバック）から JSON ローカライズテーブルを読み込むよう構成します。
        /// </summary>
        /// <param name="builder">構成対象の <see cref="LocalizationBuilder"/>。</param>
        /// <param name="basePaths">優先順に探索する <c>res://</c> または <c>user://</c> ベースパス群。</param>
        /// <returns>メソッドチェーン用の <see cref="LocalizationBuilder"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> または <paramref name="basePaths"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="basePaths"/> が空、またはいずれかのパスが不正な場合。</exception>
        public static LocalizationBuilder WithGodotJsonFiles(
            this LocalizationBuilder builder,
            params string[] basePaths
        )
        {
            ArgumentNullException.ThrowIfNull(builder);
            return builder.WithLoader(new GodotJsonTextTableLoader(basePaths));
        }
    }
}
