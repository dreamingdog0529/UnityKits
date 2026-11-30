namespace SceneScope.TestFixtures
{
    /// <summary>
    /// PlayMode テストシーンの名前とパスとアドレスの、唯一の置き場所です。エディタの
    /// セットアップスクリプト（シーンの生成と Addressables への登録）と、テストコード
    /// （シーン参照の構築と確認）の両方から参照されます。ビルトインのシーンはパスで
    /// 識別するので、遷移に使うのは <see cref="SceneAPath"/> などのパス定数です。
    /// </summary>
    public static class TestSceneNames
    {
        public const string SceneA = "TestSceneA";
        public const string SceneB = "TestSceneB";
        public const string AddressableScene = "TestSceneAddressable";
        public const string AddressableSceneAddress = "TestSceneAddressable";

        public const string SceneAPath = "Assets/Tests/Scenes/TestSceneA.unity";
        public const string SceneBPath = "Assets/Tests/Scenes/TestSceneB.unity";

        /// <summary>SceneA と同名で、別フォルダーにあるシーンです。同名シーンの区別（I3）の確認に使います。</summary>
        public const string DuplicateSceneAPath = "Assets/Tests/Scenes/Duplicate/TestSceneA.unity";
    }
}
