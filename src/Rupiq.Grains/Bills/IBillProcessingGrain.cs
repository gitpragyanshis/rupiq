using Orleans;
using Rupiq.Core.Bills;

namespace Rupiq.Grains.Bills;

public interface IBillProcessingGrain : IGrainWithGuidKey
{
    Task ProcessAsync();
    Task<BillStage> GetStageAsync();
}
