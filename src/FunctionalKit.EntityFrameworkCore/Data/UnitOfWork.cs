using FunctionalKit.Data.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace FunctionalKit.Data;

/// <summary>
/// Unit of Work implementation for specific DbContext
/// </summary>
/// <typeparam name="TContext">DbContext type</typeparam>
public class UnitOfWork<TContext> : IUnitOfWork<TContext> where TContext : DbContext
{
    private readonly TContext _context;
    private readonly Dictionary<(Type Entity, Type Key), object> _repositories = new();

    public UnitOfWork(TContext context)
    {
        _context = context;
    }

    public TContext Context => _context;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }

    public IRepository<T, TKey> Repository<T, TKey>() where T : class
    {
        var type = (typeof(T), typeof(TKey));

        if (_repositories.TryGetValue(type, out var value))
            return (IRepository<T, TKey>)value;

        var repository = new GenericRepository<T, TKey, TContext>(_context);
        _repositories[type] = repository;
        
        return repository;
    }

    /// <summary>
    /// Does not dispose the DbContext: the dependency injection container that created it owns it.
    /// </summary>
    public void Dispose()
    {
        _repositories.Clear();
        GC.SuppressFinalize(this);
    }
}
