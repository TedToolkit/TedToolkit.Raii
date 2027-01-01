using TedToolkit.Raii;

namespace Validation.Tests;

// Keep this collectible assembly free of the test runner's registration hooks.
public sealed class PluginGuard : RaiiGuard
{
    protected override void Exit() { }
}
