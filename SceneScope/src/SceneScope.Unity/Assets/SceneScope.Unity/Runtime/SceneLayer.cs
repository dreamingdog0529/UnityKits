using System;

namespace SceneScope
{
    /// <summary>
    /// シーンのグループを表す値オブジェクトです。<see cref="ISceneNavigator"/> には最初から
    /// <see cref="Screen"/>（排他・全面表示）と <see cref="Overlay"/>（重ね表示。複数のシーンを
    /// 同時にアクティブにできます）の2つがあります。レイヤーを足したいときは
    /// <see cref="SceneLayer(string)"/> で作って、<see cref="ISceneNavigator.RegisterLayer"/>
    /// で登録してください。
    /// </summary>
    public readonly struct SceneLayer : IEquatable<SceneLayer>
    {
        /// <summary>
        /// 排他・全面表示のレイヤーです。一番上のシーン1つだけをロードしておく作り直し方式で、
        /// Push でアンロードし、戻るときに読み直します。<see cref="ISceneNavigator"/> の
        /// 呼び出しでレイヤーを指定しない場合は、このレイヤーへの呼び出しとして扱います。
        /// </summary>
        public static readonly SceneLayer Screen = new("Screen");

        /// <summary>
        /// 重ねて部分表示するレイヤーです。Push しても下のシーンをアンロードしないので、複数の
        /// シーンを同時にアクティブにできます。Pop では、既定でアンロードせずに状態を保ちます
        /// （<see cref="LayerPolicy.PreserveOnPopDefault"/>）。
        /// </summary>
        public static readonly SceneLayer Overlay = new("Overlay");

        readonly string _name;

        public SceneLayer(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("The value cannot be an empty string.", nameof(name));
            _name = name;
        }

        public string Name =>
            _name
            ?? throw new InvalidOperationException(
                $"{nameof(SceneLayer)} is not initialized. Use {nameof(SceneLayer)}.{nameof(Screen)}, {nameof(SceneLayer)}.{nameof(Overlay)}, or construct with a name."
            );

        public bool Equals(SceneLayer other) => _name == other._name;

        public override bool Equals(object obj) => obj is SceneLayer other && Equals(other);

        public override int GetHashCode() => _name?.GetHashCode() ?? 0;

        public override string ToString() => _name ?? "(uninitialized)";

        public static bool operator ==(SceneLayer left, SceneLayer right) => left.Equals(right);

        public static bool operator !=(SceneLayer left, SceneLayer right) => !left.Equals(right);
    }
}
