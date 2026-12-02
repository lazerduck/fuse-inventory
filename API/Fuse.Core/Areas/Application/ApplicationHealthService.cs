using Fuse.Core.Interfaces;
using Fuse.Core.Models;

namespace Fuse.Core.Areas.Application;

public class ApplicationHealthService(IFuseStore fuseStore) : IApplicationHealthService
{
    public async Task<ApplicationHealth> GetApplicationHealth(Guid applicationId)
    {
        var store = await fuseStore.GetAsync();
        var application = store.Applications.FirstOrDefault(a => a.Id == applicationId);
        if (application == null)
        {
            throw new KeyNotFoundException($"Application with ID {applicationId} not found.");
        }

        return ApplicationHealth.FromApplication(application);
    }

    public async Task<List<ApplicationHealth>> GetAllApplicationHealths()
    {
        var store = await fuseStore.GetAsync();
        return store.Applications.Select(ApplicationHealth.FromApplication).ToList();
    }
}
