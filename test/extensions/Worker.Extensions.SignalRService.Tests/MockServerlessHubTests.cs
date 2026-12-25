using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.SignalRService;
using Microsoft.Azure.SignalR.Management;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Worker.Extensions.SignalRService.Tests;

/// <summary>
/// Tests how to mock the <see cref="ServerlessHub"/> from the user's perspective.
/// </summary>
public class MockServerlessHubTests
{
    public class ChatRoom : ServerlessHub
    {
        [ActivatorUtilitiesConstructor]
        public ChatRoom(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        public ChatRoom(ServiceHubContext serviceHubContext) : base(serviceHubContext)
        {
        }

        public Task<BinaryData> Negotiate() => NegotiateAsync();

        public async Task Say([SignalRTrigger(nameof(ChatRoom), "messages", nameof(Say), "groupName", "words")] SignalRInvocationContext invocationContext, string groupName, string word)
        {
            await Clients.Group(groupName).SendAsync(nameof(Say), word);
        }
    }

    [Fact]
    public async Task TestChatRoom()
    {
        var mock = new Mock<IClientProxy>();
        var chatRoom = new ChatRoom(Mock.Of<ServiceHubContext>(context => context.Clients.Group("groupName") == mock.Object));
        var invocationContext = new SignalRInvocationContext
        {
            Arguments = new object[] { "roomName" },
            Category = SignalRInvocationCategory.Messages,
            Event = nameof(ChatRoom.Say),
            Hub = nameof(ChatRoom),
            ConnectionId = "connectionId",
            UserId = "userId"
        };
        await chatRoom.Say(invocationContext, "groupName", "word");
        mock.Verify(client => client.SendCoreAsync(nameof(ChatRoom.Say), new[] { "word" }, default), Times.Once);
    }

    [Fact]
    public async Task NegotiateWithoutRefreshKeepsLegacyResponse()
    {
        var context = new Mock<ServiceHubContext>(MockBehavior.Strict);
        context.Setup(hub => hub.NegotiateAsync(It.IsAny<NegotiationOptions>(), default))
            .ReturnsAsync(new NegotiationResponse { Url = "https://example.test", AccessToken = "access-token" });

        var response = await new ChatRoom(context.Object).Negotiate();
        using var json = JsonDocument.Parse(response.ToMemory());

        Assert.Equal("https://example.test", json.RootElement.GetProperty("url").GetString());
        Assert.Equal("access-token", json.RootElement.GetProperty("accessToken").GetString());
        Assert.False(json.RootElement.TryGetProperty("tokenLifetimeSeconds", out _));
    }

    public class StronglyTypedChatRoom : ServerlessHub<IChatRoom>
    {
        [ActivatorUtilitiesConstructor]
        public StronglyTypedChatRoom(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        public StronglyTypedChatRoom(ServiceHubContext<IChatRoom> serviceHubContext) : base(serviceHubContext)
        {
        }

        public Task<NegotiationResult> NegotiateWithRefresh(NegotiationOptions options, CancellationToken cancellationToken) =>
            NegotiateWithTokenLifetimeAsync(options, cancellationToken);

        public Task<RefreshConnectionAuthenticationResult> Refresh(string connectionToken, RefreshConnectionAuthenticationOptions options, CancellationToken cancellationToken) =>
            RefreshConnectionAuthenticationAsync(connectionToken, options, cancellationToken);

        public Task<ConnectionClaims> GetClaims(string connectionToken, CancellationToken cancellationToken) =>
            GetConnectionClaimsAsync(connectionToken, cancellationToken);

        public async Task Say([SignalRTrigger(nameof(ChatRoom), "messages", nameof(Say), "groupName", "words")] SignalRInvocationContext invocationContext, string groupName, string word)
        {
            await Clients.Group(groupName).Say(word);
        }
    }

    public interface IChatRoom
    {
        Task Say(string word);
    }

    [Fact]
    public async Task TestStronglyTypedRoom()
    {
        var mock = new Mock<IChatRoom>();
        var chatRoom = new StronglyTypedChatRoom(Mock.Of<ServiceHubContext<IChatRoom>>(context => context.Clients.Group("groupName") == mock.Object));
        var invocationContext = new SignalRInvocationContext
        {
            Arguments = new object[] { "roomName" },
            Category = SignalRInvocationCategory.Messages,
            Event = nameof(ChatRoom.Say),
            Hub = nameof(ChatRoom),
            ConnectionId = "connectionId",
            UserId = "userId"
        };
        await chatRoom.Say(invocationContext, "groupName", "word");
        mock.Verify(client => client.Say("word"), Times.Once);
    }

    [Fact]
    public void TypedHubUsesTypedContextForAuthenticationRefresh()
    {
        const string connectionToken = "connection-token";
        using var cancellationSource = new CancellationTokenSource();
        var cancellationToken = cancellationSource.Token;
        var negotiationOptions = new NegotiationOptions { TokenLifetime = TimeSpan.FromMinutes(2) };
        var refreshOptions = new RefreshConnectionAuthenticationOptions { UserId = "user" };
        var negotiation = new TaskCompletionSource<NegotiationResult>().Task;
        var refresh = new TaskCompletionSource<RefreshConnectionAuthenticationResult>().Task;
        var claims = new TaskCompletionSource<ConnectionClaims>().Task;
        var context = new Mock<ServiceHubContext<IChatRoom>>(MockBehavior.Strict);
        context.Setup(hub => hub.NegotiateWithTokenLifetimeAsync(negotiationOptions, cancellationToken)).Returns(negotiation);
        context.Setup(hub => hub.RefreshConnectionAuthenticationAsync(connectionToken, refreshOptions, cancellationToken)).Returns(refresh);
        context.Setup(hub => hub.GetConnectionClaimsAsync(connectionToken, cancellationToken)).Returns(claims);
        var chatRoom = new StronglyTypedChatRoom(context.Object);

        Assert.Same(negotiation, chatRoom.NegotiateWithRefresh(negotiationOptions, cancellationToken));
        Assert.Same(refresh, chatRoom.Refresh(connectionToken, refreshOptions, cancellationToken));
        Assert.Same(claims, chatRoom.GetClaims(connectionToken, cancellationToken));
    }
}
