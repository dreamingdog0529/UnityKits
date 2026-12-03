using System;

namespace UnityKits.SceneScope.Navigation
{
    /// <summary>
    /// 結果を返す画面の呼び出しの結果。Complete を経ない閉鎖では HasResult が false になり、Result は読めない。
    /// </summary>
    public readonly struct ScreenCallResult<TResult>
    {
        private readonly TResult _result;

        internal ScreenCallResult(bool hasResult, TResult result)
        {
            HasResult = hasResult;
            _result = result;
        }

        public bool HasResult { get; }

        public TResult Result => HasResult ? _result : throw new InvalidOperationException("結果なしで閉じられたため、結果は無い");
    }
}
