using System.Runtime.CompilerServices;
using Regard.Localization;

namespace Regard.Core.Tests;

/// <summary>Tests run in English unless a test asks for another language (<c>Loc.Scope("de")</c>), whatever the Windows language of the machine is.</summary>
internal static class TestLanguage
{
    [ModuleInitializer]
    internal static void Init() => Loc.Apply("en");
}
