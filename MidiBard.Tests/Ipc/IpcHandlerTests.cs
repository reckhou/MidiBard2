using System.Reflection;

using MidiBard.Ipc;

using ZuneCommon.Ipc;

namespace MidiBard.Tests.Ipc;

public class IpcHandlerTests
{
    private static IEnumerable<(Type Handler, IpcMessageType Type)> HandledTypes() =>
        typeof(IIpcHandler).Assembly.GetTypes()
            .Where(t => typeof(IIpcHandler).IsAssignableFrom(t) && t is { IsClass: true, IsAbstract: false })
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Select(m => m.GetCustomAttribute<IpcHandleAttribute>()?.MessageType)
                .OfType<IpcMessageType>()
                .Select(type => (t, type)));

    [Fact]
    public void EveryMessageTypeHasAtMostOneHandler()
    {
        // The bus keeps the last handler registered for a type, so a duplicate would silently replace one.
        var duplicates = HandledTypes()
            .GroupBy(h => h.Type)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(h => h.Handler.Name))}");

        duplicates.ShouldBeEmpty();
    }

    [Fact]
    public void NoHandlerIsLeftOnIpcProvider()
    {
        typeof(IpcProvider).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<IpcHandleAttribute>() != null)
            .ShouldBeEmpty();
    }
}
