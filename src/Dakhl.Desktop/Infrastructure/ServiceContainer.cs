namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Minimal constructor-injection container. Services are registered once and
/// resolved lazily as singletons; dependencies are satisfied from the
/// constructor parameter types. Keeping this tiny avoids a third-party
/// dependency while letting the UI depend on a single composition root
/// (<see cref="AppServices"/>) instead of building services by hand.
/// </summary>
public sealed class ServiceContainer
{
    private readonly Dictionary<Type, Type> _registrations = new();
    private readonly Dictionary<Type, object> _instances = new();

    public void AddSingleton<TService>(TService instance) where TService : class
        => _instances[typeof(TService)] = instance;

    public void AddSingleton<TService, TImplementation>()
        where TImplementation : class, TService
        => _registrations[typeof(TService)] = typeof(TImplementation);

    public void AddSingleton<TService>() where TService : class
        => _registrations[typeof(TService)] = typeof(TService);

    public TService Get<TService>() => (TService)Resolve(typeof(TService));

    private bool CanResolve(Type serviceType)
        => _instances.ContainsKey(serviceType) || _registrations.ContainsKey(serviceType);

    private object Resolve(Type serviceType)
    {
        if (_instances.TryGetValue(serviceType, out var existing)) return existing;

        if (!_registrations.TryGetValue(serviceType, out var implementation))
            throw new InvalidOperationException(
                $"سرویس {serviceType.Name} در محفظه سرویس‌ها ثبت نشده است.");

        var constructor = implementation.GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First();
        var arguments = constructor.GetParameters()
            .Select(p => CanResolve(p.ParameterType)
                ? Resolve(p.ParameterType)
                : p.HasDefaultValue
                    ? p.DefaultValue
                    : throw new InvalidOperationException(
                        $"سرویس {p.ParameterType.Name} برای ساخت {implementation.Name} ثبت نشده است."))
            .ToArray();
        var created = Activator.CreateInstance(implementation, arguments)
                      ?? throw new InvalidOperationException(
                          $"ساخت سرویس {implementation.Name} ناموفق بود.");
        _instances[serviceType] = created;
        return created;
    }
}
