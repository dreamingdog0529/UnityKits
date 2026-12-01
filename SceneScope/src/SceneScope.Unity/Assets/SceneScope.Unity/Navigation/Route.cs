#nullable enable
namespace SceneScope.Navigation
{
    /// <summary>画面遷移の行き先と、その画面への入力を表す型の基底</summary>
    public abstract class Route { }

    /// <summary>
    /// 結果を返す画面の行き先。通常の Push ではなく Invoke で開き、
    /// 呼び出し側は閉じるまで待って結果を受け取る
    /// </summary>
    public abstract class Route<TResult> : Route { }
}
