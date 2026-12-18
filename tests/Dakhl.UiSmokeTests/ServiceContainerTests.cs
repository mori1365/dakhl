using Dakhl.Desktop.Infrastructure;
using Xunit;

namespace Dakhl.UiSmokeTests;

public sealed class ServiceContainerTests
{
    private sealed class Dependency
    {
    }

    private sealed class ServiceWithOptionalDependency
    {
        public ServiceWithOptionalDependency(Dependency? dependency = null)
            => Dependency = dependency;

        public Dependency? Dependency { get; }
    }

    [Fact]
    public void Resolve_UsesDefault_WhenOptionalDependencyIsNotRegistered()
    {
        var services = new ServiceContainer();
        services.AddSingleton<ServiceWithOptionalDependency>();

        var resolved = services.Get<ServiceWithOptionalDependency>();

        Assert.Null(resolved.Dependency);
    }

    [Fact]
    public void Resolve_UsesRegisteredService_ForOptionalDependency()
    {
        var dependency = new Dependency();
        var services = new ServiceContainer();
        services.AddSingleton(dependency);
        services.AddSingleton<ServiceWithOptionalDependency>();

        var resolved = services.Get<ServiceWithOptionalDependency>();

        Assert.Same(dependency, resolved.Dependency);
    }
}
