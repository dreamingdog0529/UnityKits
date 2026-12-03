using System;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

internal static class AssertEx
{
    internal static TException Throws<TException>(Action action)
        where TException : Exception => Assert.Throws<TException>(action)!;
}
