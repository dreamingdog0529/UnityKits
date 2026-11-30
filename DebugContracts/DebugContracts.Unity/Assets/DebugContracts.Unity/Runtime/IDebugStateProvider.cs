#nullable enable

namespace DebugContracts
{
    /// <summary>
    /// デバッグ用スナップショットへ、自分の状態セクションを提供する仕組み。
    /// 新しい機能を追加するときは、その機能のアセンブリ内にこのプロバイダを実装し、
    /// ルートの DI へ登録することが標準形。スナップショットを組み立てる側は
    /// 機能ごとの内部を覗きに行かず、プロバイダが返した DTO をそのまま JSON 化する。
    /// </summary>
    public interface IDebugStateProvider
    {
        string SectionName { get; }

        object CaptureState();
    }
}
