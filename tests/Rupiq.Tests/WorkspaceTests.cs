using Microsoft.AspNetCore.Http;
using Rupiq.Core;
using Xunit;

public class WorkspaceTests
{
    [Theory]
    [InlineData("/api/demo/history")]
    [InlineData("/api/demo/inbox")]
    [InlineData("/api/demo/reset")]
    [InlineData("/api/demo/session")]
    public void SimulationRoutesNeverSelectPersonalLedger(string path)
    {
        var request = new DefaultHttpContext().Request;
        request.Path = path;
        request.Headers["X-Rupiq-Personal"] = "local";
        Assert.False(GuestSessions.IsPersonalRequest(request, "local"));
    }

    [Theory]
    [InlineData("/api/expenses")]
    [InlineData("/api/bills")]
    [InlineData("/api/chat/voice/turn")]
    public void GuestHeadersCannotFallBackToPersonal(string path)
    {
        var request = new DefaultHttpContext().Request;
        request.Path = path;
        Assert.False(GuestSessions.IsPersonalRequest(request, null));
        Assert.False(GuestSessions.IsPersonalRequest(request, "local"));
        request.Headers["X-Rupiq-Personal"] = "local";
        Assert.False(GuestSessions.IsPersonalRequest(request, "wrong"));
        Assert.True(GuestSessions.IsPersonalRequest(request, "local"));
        request.Headers["X-Rupiq-Guest"] = "expired";
        Assert.False(GuestSessions.IsPersonalRequest(request, "local"));
    }

    [Fact]
    public void GuestWritesUseTheirOwnLedger()
    {
        var guest = Guid.NewGuid();
        var personal = new Ledger();
        var simulation = new Ledger { GuestId = guest };
        Assert.False(personal.Sample);
        Assert.Equal(LocalProfiles.Personal, personal.Id);
        Assert.True(simulation.Sample);
        Assert.Equal(guest, simulation.Id);
    }
}
