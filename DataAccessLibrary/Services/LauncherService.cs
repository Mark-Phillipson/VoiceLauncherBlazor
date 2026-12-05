using DataAccessLibrary.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DataAccessLibrary.Services
{
    public class LauncherService
    {
        private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
        private readonly IMemoryCache _cache;
        private const string LAUNCHERS_CACHE_KEY = "launchers";
        private const string MULTIPLE_LAUNCHERS_CACHE_KEY = "multiple_launchers";
        private static readonly TimeSpan _cacheDuration = TimeSpan.FromHours(1);

        // Every cache entry written by this service is tied to this token. Cancelling it (and swapping in a
        // fresh source) expires all of them at once. The cache is a shared singleton while this service is
        // scoped, so the source has to be static.
        private static CancellationTokenSource _cacheResetSource = new CancellationTokenSource();

        public LauncherService(IDbContextFactory<ApplicationDbContext> context, IMemoryCache cache)
        {
            _contextFactory = context;
            _cache = cache;
        }

        private static MemoryCacheEntryOptions CreateCacheOptions()
        {
            return new MemoryCacheEntryOptions()
                .SetAbsoluteExpiration(_cacheDuration)
                .AddExpirationToken(new CancellationChangeToken(Volatile.Read(ref _cacheResetSource).Token));
        }

        public async Task<List<MultipleLauncher>> GetMultipleLaunchersAsync(string? SearchTerm = null)
        {
            string cacheKey = $"{MULTIPLE_LAUNCHERS_CACHE_KEY}_{SearchTerm}";
            
            List<MultipleLauncher>? multipleLaunchers;
            if (!_cache.TryGetValue(cacheKey, out multipleLaunchers))
            {
                using var context = _contextFactory.CreateDbContext();
                var query = context.MultipleLauncher
                    .Include(i => i.LaunchersMultipleLauncherBridges)
                    .ThenInclude(t => t.Launcher)
                    .OrderBy(v => v.Description)
                    .AsQueryable();

                if (SearchTerm != null)
                {
                    query = query.Where(v => v.Description != null && v.Description.Contains(SearchTerm));
                }

                multipleLaunchers = await query.ToListAsync();
                _cache.Set(cacheKey, multipleLaunchers, CreateCacheOptions());
            }

            return multipleLaunchers ?? new List<MultipleLauncher>();
        }

        public async Task<List<Launcher>> GetLaunchersAsync(string? searchTerm = null, string? sortColumn = null, string? sortType = null, int? categoryIdFilter = null, int maximumRows = 400)
        {
            string cacheKey = $"{LAUNCHERS_CACHE_KEY}_{searchTerm}_{sortColumn}_{sortType}_{categoryIdFilter}_{maximumRows}";
            
            List<Launcher>? launchers;
            if (!_cache.TryGetValue(cacheKey, out launchers))
            {
                using var context = _contextFactory.CreateDbContext();
                var query = context.Launcher
                    .Include(i => i.Category)
                    .Include(i => i.Computer)
                    .OrderBy(v => v.Name)
                    .AsQueryable();

                if (!string.IsNullOrEmpty(searchTerm))
                {
                    query = query.Where(v => v.Name.Contains(searchTerm) || v.CommandLine.Contains(searchTerm));
                }

                if (sortType != null && sortColumn != null)
                {
                    if (sortColumn == "CategoryName")
                    {
                        query = sortType == "Ascending" 
                            ? query.OrderBy(v => v.Category.CategoryName)
                            : query.OrderByDescending(v => v.Category.CategoryName);
                    }
                }

                if (categoryIdFilter.HasValue)
                {
                    query = query.Where(v => v.CategoryId == categoryIdFilter.Value);
                }

                launchers = await query.Take(maximumRows).ToListAsync();
                _cache.Set(cacheKey, launchers, CreateCacheOptions());
            }

            return launchers ?? new List<Launcher>();
        }

        // Cache individual launcher lookups too
        public async Task<Launcher?> GetLauncherAsync(int launcherId)
        {
            string cacheKey = $"launcher_{launcherId}";
            
            Launcher? launcher;
            if (!_cache.TryGetValue(cacheKey, out launcher))
            {
                using var context = _contextFactory.CreateDbContext();
                launcher = await context.Launcher
                    .Include(i => i.Category)
                    .Include(n => n.Computer)
                    .FirstOrDefaultAsync(v => v.Id == launcherId);

                if (launcher != null)
                {
                    _cache.Set(cacheKey, launcher, CreateCacheOptions());
                }
            }

            return launcher;
        }

        public void InvalidateCache(string pattern = "*")
        {
            if (pattern == "*")
            {
                // Expire every entry created by this service. (The previous implementation reflected on a
                // private MemoryCache field that no longer exists in current .NET, so it removed nothing.)
                var previous = Interlocked.Exchange(ref _cacheResetSource, new CancellationTokenSource());
                try
                {
                    previous.Cancel();
                }
                finally
                {
                    previous.Dispose();
                }
            }
            else
            {
                _cache.Remove(pattern);
            }
        }

        public async Task<string> SaveLauncher(Launcher launcher)
        {
            using var context = _contextFactory.CreateDbContext();

            if (launcher.Id > 0)
            {
                var existingLauncher = context.Launcher.FirstOrDefault(l => l.Id == launcher.Id);

                if (existingLauncher != null)
                {
                    existingLauncher.Name = launcher.Name;
                    existingLauncher.CommandLine = launcher.CommandLine;
                    existingLauncher.CategoryId = launcher.CategoryId;
                    existingLauncher.ComputerId = launcher.ComputerId;
                    existingLauncher.Favourite = launcher.Favourite;
                    existingLauncher.Icon = launcher.Icon;
                }
            }
            else
            {
                context.Launcher.Add(launcher);
            }

            try
            {
                await context.SaveChangesAsync();
                // Invalidate cache after successful save
                InvalidateCache();
                return $"Launcher Saved Successfully! {DateTime.UtcNow:h:mm:ss tt zz}";
            }
            catch (Exception exception)
            {
                return exception.Message;
            }
        }

        public async Task<string> DeleteLauncher(int launcherId)
        {
            using var context = _contextFactory.CreateDbContext();
            var launcher = await context.Launcher.FindAsync(launcherId);
            if (launcher != null)
            {
                context.Launcher.Remove(launcher);
                await context.SaveChangesAsync();
                // Invalidate cache after successful deletion
                InvalidateCache();
                return "Launcher deleted successfully!";
            }
            return "Launcher not found";
        }

        public async Task<string> SaveBridge(LauncherMultipleLauncherBridge bridge)
        {
            using var context = _contextFactory.CreateDbContext();
            if (bridge.Id > 0)
            {
                context.LauncherMultipleLauncherBridge.Update(bridge);
            }
            else
            {
                context.LauncherMultipleLauncherBridge.Add(bridge);
            }
            await context.SaveChangesAsync();
            // Invalidate cache since bridge relationships changed
            InvalidateCache();
            return "successfully saved!";
        }
        public async Task<string> SaveMultipleLauncher(MultipleLauncher multipleLauncher)
        {
            using var context = _contextFactory.CreateDbContext();
            if (multipleLauncher.Id > 0)
            {
                context.MultipleLauncher.Update(multipleLauncher);
            }
            else
            {
                context.MultipleLauncher.Add(multipleLauncher);
            }
            await context.SaveChangesAsync();
            InvalidateCache();
            return "Successfully Saved Multiple Launcher!";
        }

        private async Task RemoveBridges(MultipleLauncher multipleLauncher)
        {
            using var context = _contextFactory.CreateDbContext();
            foreach (var bridge in context.LauncherMultipleLauncherBridge.Where(v => v.MultipleLauncherId == multipleLauncher.Id))
            {
                context.LauncherMultipleLauncherBridge.Remove(bridge);
            }
            await context.SaveChangesAsync();
        }

        public async Task<string> DeleteMultipleLauncher(int multipleLauncherId)
        {
            using var context = _contextFactory.CreateDbContext();
            var multipleLauncher = await context.MultipleLauncher.Where(v => v.Id == multipleLauncherId).FirstOrDefaultAsync();

            if (multipleLauncher != null)
            {
                await RemoveBridges(multipleLauncher);
                context.MultipleLauncher.Remove(multipleLauncher);
            }
            await context.SaveChangesAsync();
            InvalidateCache();
            return "Multiple Launcher has been deleted successfully!";
        }
        public async Task<string> DeleteBridge(LauncherMultipleLauncherBridge bridge)
        {
            using var context = _contextFactory.CreateDbContext();
            // Look the link up by id rather than removing the (possibly stale, cached) object graph. If it has
            // already been deleted there is nothing left to do, so don't treat that as an error.
            var existing = await context.LauncherMultipleLauncherBridge.FirstOrDefaultAsync(b => b.Id == bridge.Id);
            if (existing != null)
            {
                context.LauncherMultipleLauncherBridge.Remove(existing);
                await context.SaveChangesAsync();
            }
            InvalidateCache();
            return "Deleted successfully!";
        }
        public async Task<List<Launcher>> SaveAllLaunchers(List<Launcher> launchers)
        {
            foreach (var launcher in launchers)
            {
                await SaveLauncher(launcher);
            }
            return launchers;
        }
        public async Task<List<MultipleLauncher>> SaveAllMultipleLauncher(List<MultipleLauncher> multipleLaunchers)
        {
            foreach (var multipleLauncher in multipleLaunchers)
            {
                await SaveMultipleLauncher(multipleLauncher);
            }
            return multipleLaunchers;
        }

        // ---------------------------------------------------------------
        // Multi-launch (issue #102): launch every launcher linked to a
        // MultipleLauncher with a single call / voice command.
        // These deliberately bypass the memory cache so edits made on the
        // Multiple Launchers page are always honoured.
        // ---------------------------------------------------------------

        /// <summary>
        /// Finds a Multiple Launcher by description: exact (case-insensitive) match first,
        /// otherwise the shortest description that contains the supplied text.
        /// </summary>
        public async Task<MultipleLauncher?> FindMultipleLauncherAsync(string? nameOrDescription)
        {
            var term = nameOrDescription?.Trim();
            if (string.IsNullOrEmpty(term))
            {
                return null;
            }
            var lower = term.ToLower();

            using var context = _contextFactory.CreateDbContext();
            IQueryable<MultipleLauncher> query = context.MultipleLauncher
                .Include(i => i.LaunchersMultipleLauncherBridges)
                .ThenInclude(t => t.Launcher);

            var exact = await query.FirstOrDefaultAsync(m => m.Description != null && m.Description.ToLower() == lower);
            if (exact != null)
            {
                return exact;
            }

            return await query
                .Where(m => m.Description != null && m.Description.ToLower().Contains(lower))
                .OrderBy(m => m.Description!.Length)
                .ThenBy(m => m.Description)
                .FirstOrDefaultAsync();
        }

        public async Task<MultipleLaunchResult> LaunchMultipleByNameAsync(string? nameOrDescription)
        {
            var query = nameOrDescription?.Trim() ?? string.Empty;
            var multipleLauncher = await FindMultipleLauncherAsync(query);
            return await LaunchBridgesAsync(multipleLauncher, query);
        }

        public async Task<MultipleLaunchResult> LaunchMultipleByIdAsync(int multipleLauncherId)
        {
            using var context = _contextFactory.CreateDbContext();
            var multipleLauncher = await context.MultipleLauncher
                .Include(i => i.LaunchersMultipleLauncherBridges)
                .ThenInclude(t => t.Launcher)
                .FirstOrDefaultAsync(m => m.Id == multipleLauncherId);
            return await LaunchBridgesAsync(multipleLauncher, multipleLauncherId.ToString());
        }

        private static async Task<MultipleLaunchResult> LaunchBridgesAsync(MultipleLauncher? multipleLauncher, string query)
        {
            var result = new MultipleLaunchResult { Query = query };
            if (multipleLauncher == null)
            {
                return result;
            }

            result.Found = true;
            result.MultipleLauncherId = multipleLauncher.Id;
            result.Description = multipleLauncher.Description;

            // Launch in the order the launchers were linked to the Multiple Launcher.
            var launchers = multipleLauncher.LaunchersMultipleLauncherBridges
                .Where(b => b.Launcher != null)
                .OrderBy(b => b.Id)
                .Select(b => b.Launcher)
                .ToList();

            for (var index = 0; index < launchers.Count; index++)
            {
                var launcher = launchers[index];
                if (LauncherProcessStarter.TryStart(launcher, out var error))
                {
                    result.Started.Add(launcher.Name);
                }
                else
                {
                    result.Failed.Add($"{launcher.Name} ({error})");
                }

                // Small pause so windows open in a predictable order.
                if (index < launchers.Count - 1)
                {
                    await Task.Delay(250);
                }
            }
            return result;
        }
    }
}
