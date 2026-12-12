using Majik.Client.Presentation.Match;
using Majik.Client.Ui.Interaction;
using Majik.Client.Session.Online;
using Majik.Client.Session.Scripting;
using Microsoft.Extensions.Time.Testing;

namespace Majik.Client.Session.Tests.Online;

[Collection(EngineSessionCollection.Name)]
public sealed class ReconnectTests
{
    /// <summary>A forwarder for Bob and a guest whose reconnects open fresh in-memory links that
    /// resume the way <see cref="OnlineHost"/> does.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        public readonly List<TestDuplex> Links = new();
        public readonly HostForwarder Forwarder;
        public readonly RemoteGameSession Guest;
        public volatile bool Reachable = true;
        public int Resumes;

        public Rig(GameHost host, TimeProvider time, TimeSpan grace)
        {
            Forwarder = new HostForwarder(host, Seat.Bob, "Bob", "token", time, grace);
            var (hostEnd, hostInbox, guestEnd, guestInbox) = Link(time);
            Forwarder.Attach(hostEnd, hostInbox);
            Guest = new RemoteGameSession(guestEnd, guestInbox, new Welcome(host.PlayerId(Seat.Bob), "Alice", "Burn", "token", "modern"), time,
                async (lastSeq, ct) =>
                {
                    if (!Reachable) throw new IOException("unreachable");
                    var (h, hi, g, gi) = Link(time);
                    _ = Task.Run(async () =>
                    {
                        if (await Handshake.FirstMessageAsync(h, hi, time, default) is Resume r)
                        {
                            Forwarder.Attach(h, hi, r.LastSeq);
                        }
                    });
                    var resumed = (Resumed)await Handshake.OpenAsync(g, gi, new Resume("token", lastSeq), time, ct);
                    Interlocked.Increment(ref Resumes);
                    return (g, gi, resumed.NextSeq);
                }, grace);
        }

        public TestDuplex Current => Links[^1];

        private (Connection, System.Threading.Channels.ChannelReader<WireMessage>, Connection, System.Threading.Channels.ChannelReader<WireMessage>) Link(TimeProvider time)
        {
            var link = TestDuplex.Create();
            lock (Links) Links.Add(link);
            var h = new Connection(link.A, time, guardFloods: true);
            var g = new Connection(link.B, time, guardFloods: false);
            return (h, h.StartInbox(), g, g.StartInbox());
        }

        public async ValueTask DisposeAsync()
        {
            await Guest.DisposeAsync();
            await Forwarder.DisposeAsync();
        }
    }

    private static async Task<SeatLog> LocalBob(int seed)
    {
        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", seed);
        var a = TwoSeatGame.PlaySeatAsync(host.SessionFor(Seat.Alice), new SimplePromptAnswerer(AnswerPolicy.Active));
        var bob = await TwoSeatGame.PlaySeatAsync(host.SessionFor(Seat.Bob), new SimplePromptAnswerer(AnswerPolicy.Active));
        await a;
        return bob;
    }

    [Fact]
    public async Task DeclarationReview_SurvivesGrace_AndAResentAnswerIsAppliedOnce()
    {
        await using var host = StartDeclarationReviewHost();
        var time = new FakeTimeProvider();
        var grace = TimeSpan.FromSeconds(90);
        await using var rig = new Rig(host, time, grace);
        var alice = TwoSeatGame.PlaySeatAsync(host.SessionFor(Seat.Alice), new SimplePromptAnswerer(AnswerPolicy.Passive));
        var (prompt, defender) = await DeclarationReviewTests.ReachReview(rig.Guest);
        var plan = new AttackPlan(prompt, defender);
        plan.Declarations.Should().Equal(prompt.Raw.ProposedAttackers!);
        prompt.Notice.Should().Contain("was not paid");

        rig.Reachable = false;
        rig.Current.CutNow();
        await Eventually.True(() => rig.Forwarder.State == ConnectionState.Reconnecting && rig.Guest.State == ConnectionState.Reconnecting);
        rig.Forwarder.GraceEndsAt.Should().Be(time.GetUtcNow() + grace);
        var invalidEdit = rig.Guest.SubmitAsync(Intents.NoAttack());
        invalidEdit.IsCompleted.Should().BeFalse("the guest is within grace");
        rig.Reachable = true;
        await Eventually.True(() => { time.Advance(TimeSpan.FromMilliseconds(50)); return rig.Guest.State == ConnectionState.Connected; });
        (await invalidEdit.WaitAsync(TimeSpan.FromSeconds(5))).RejectionReason.Should().Contain("508.1d");

        var deliveries = 0;
        rig.Forwarder.AfterApply = () =>
        {
            if (Interlocked.Increment(ref deliveries) == 1) rig.Current.CutNow();
            return Task.CompletedTask;
        };
        var answer = rig.Guest.SubmitAsync(plan.Command());
        await Eventually.True(() => { time.Advance(TimeSpan.FromMilliseconds(50)); return answer.IsCompleted; }, "the guest resends and gets the cached result");
        (await answer).Accepted.Should().BeTrue();
        deliveries.Should().Be(2);
        rig.Resumes.Should().Be(2);
        await DeclarationReviewTests.NextPrompt(rig.Guest);
        await rig.Guest.ConcedeAsync();
        (await alice).Events.Should().ContainSingle(e => e == "CreatureAttacksEvent|Juggernaut");
    }

    [Fact]
    public async Task DeclarationReview_GraceExpiryConcedesWithoutApplyingTheQueuedAnswer()
    {
        await using var host = StartDeclarationReviewHost();
        var time = new FakeTimeProvider();
        var grace = TimeSpan.FromSeconds(90);
        await using var rig = new Rig(host, time, grace);
        var alice = TwoSeatGame.PlaySeatAsync(host.SessionFor(Seat.Alice), new SimplePromptAnswerer(AnswerPolicy.Passive));
        var (prompt, defender) = await DeclarationReviewTests.ReachReview(rig.Guest);

        rig.Reachable = false;
        rig.Current.CutNow();
        await Eventually.True(() => rig.Forwarder.State == ConnectionState.Reconnecting && rig.Guest.State == ConnectionState.Reconnecting);
        rig.Forwarder.GraceEndsAt.Should().Be(time.GetUtcNow() + grace);
        var deliveries = 0;
        rig.Forwarder.AfterApply = () =>
        {
            Interlocked.Increment(ref deliveries);
            return Task.CompletedTask;
        };
        var queued = rig.Guest.SubmitAsync(new AttackPlan(prompt, defender).Command());
        queued.IsCompleted.Should().BeFalse();
        time.Advance(grace);

        var log = await alice;
        log.Ended!.Outcome.Should().Be(GameOutcome.Won);
        rig.Forwarder.EndText.Should().Be("Bob did not come back in time.");
        await Eventually.True(() => { time.Advance(TimeSpan.FromSeconds(1)); return queued.IsCompleted; });
        (await queued).Accepted.Should().BeFalse();
        rig.Resumes.Should().Be(0);
        // Engine #5627 can publish its own fallback attack after concession.
        // The transport must never deliver the guest's queued command.
        Volatile.Read(ref deliveries).Should().Be(0);
    }

    private static GameHost StartDeclarationReviewHost() => GameHost.Start(
        new GameHostOptions([new SeatOptions("Alice", "Burn"), new SeatOptions("Bob", "Burn")],
            5584, FirstSeat: Seat.Bob, MaxTurns: 2), DeclarationReviewPosition.Hooks(Seat.Bob));

    [Fact]
    public async Task CutsMidGame_AndALostResult_ResumeIntoTheSameGame()
    {
        var local = await LocalBob(1);

        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", 1);
        await using var rig = new Rig(host, TimeProvider.System, TimeSpan.FromSeconds(90));
        var applied = 0;
        rig.Forwarder.AfterApply = () =>
        {
            // The 30th command is applied, then the link drops before its result is sent.
            if (Interlocked.Increment(ref applied) == 30) rig.Current.CutNow();
            return Task.CompletedTask;
        };
        var a = TwoSeatGame.PlaySeatAsync(host.SessionFor(Seat.Alice), new SimplePromptAnswerer(AnswerPolicy.Active));
        var bob = await TwoSeatGame.PlaySeatAsync(rig.Guest, new SimplePromptAnswerer(AnswerPolicy.Active), afterAnswer: n =>
        {
            if (n is 10 or 60) rig.Current.CutNow();
            return Task.CompletedTask;
        });
        var alice = await a;

        alice.Problems.Concat(bob.Problems).Should().BeEmpty();
        rig.Resumes.Should().BeGreaterThanOrEqualTo(3);
        bob.Commands.Should().Equal(local.Commands, "a resent command is applied once and nothing is lost");
        bob.Events.Should().Equal(local.Events);
    }

    [Fact]
    public async Task GuestGoneLongerThanGrace_GuestSeatLoses()
    {
        var time = new FakeTimeProvider();
        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", 2);
        await using var rig = new Rig(host, time, TimeSpan.FromSeconds(90));
        await Eventually.True(() => rig.Guest.GetState() != null);
        rig.Reachable = false;
        rig.Current.CutNow();
        await Eventually.True(() => rig.Forwarder.State == ConnectionState.Reconnecting && rig.Guest.State == ConnectionState.Reconnecting);
        rig.Forwarder.GraceEndsAt.Should().Be(time.GetUtcNow() + TimeSpan.FromSeconds(90));

        // Reading GraceEndsAt above took the forwarder's lock, so its grace timer is running.
        time.Advance(TimeSpan.FromSeconds(92));

        (await HostForwarderTests.EndOf(host.SessionFor(Seat.Alice))).Outcome.Should().Be(GameOutcome.Won);
        rig.Forwarder.EndText.Should().Be("Bob did not come back in time.");
        // The guest's retry wait may start at any point after that: keep its clock moving until it
        // gives up, however many steps its thread needs.
        await Eventually.True(() =>
        {
            time.Advance(TimeSpan.FromSeconds(1));
            return rig.Guest.State == ConnectionState.Ended;
        }, "the guest gave up");
        (await HostForwarderTests.EndOf(rig.Guest)).FaultText.Should().Be("Could not reconnect to the host.");
    }

    [Fact]
    public async Task GameEndsWhileGuestIsAway_ResumeDeliversTheResult()
    {
        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", 4);
        await using var rig = new Rig(host, TimeProvider.System, TimeSpan.FromSeconds(90));
        await Eventually.True(() => rig.Guest.GetState() != null);
        rig.Reachable = false;
        rig.Current.CutNow();
        await Eventually.True(() => rig.Forwarder.State == ConnectionState.Reconnecting);
        await host.SessionFor(Seat.Alice).ConcedeAsync();
        await Eventually.True(() => rig.Forwarder.State == ConnectionState.Ended);
        rig.Reachable = true;
        var history = new List<EventMessage>();
        EndedMessage? end = null;
        await Eventually.True(() =>
        {
            while (rig.Guest.TryDequeue(out var message))
            {
                if (message is EventMessage e) history.Add(e);
                if (message is EndedMessage ended) end = ended;
            }
            return end != null;
        });
        history.Should().Contain(e => !e.IsReplay, "the initial attach is live");
        history.Should().Contain(e => e.IsReplay, "the host conceded while the guest was away");
        end!.Outcome.Should().Be(GameOutcome.Won);
    }

    [Fact]
    public async Task Outbox_KeepsNoStates_ButAResumeGetsTheCurrentOne()
    {
        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", 5);
        await using var rig = new Rig(host, TimeProvider.System, TimeSpan.FromSeconds(90));
        await Eventually.True(() => rig.Guest.GetState() != null);
        rig.Forwarder.OutboxStatesForTest().Should().Be(0);
    }

    [Fact]
    public async Task GuestConcedesWhileReconnecting_IsSentOnResume()
    {
        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", 3);
        await using var rig = new Rig(host, TimeProvider.System, TimeSpan.FromSeconds(90));
        await Eventually.True(() => rig.Guest.GetState() != null);
        rig.Reachable = false;
        rig.Current.CutNow();
        await Eventually.True(() => rig.Guest.State == ConnectionState.Reconnecting);
        await rig.Guest.ConcedeAsync();
        rig.Reachable = true;
        (await HostForwarderTests.EndOf(host.SessionFor(Seat.Alice))).Outcome.Should().Be(GameOutcome.Won);
    }

    [Fact]
    public async Task Flood_ConcedesAtOnce_NoGrace()
    {
        await using var host = TwoSeatGame.StartHost("Burn", "Yawg", 4);
        var link = TestDuplex.Create();
        var hostEnd = new Connection(link.A, TimeProvider.System, guardFloods: true);
        await using var forwarder = new HostForwarder(host, Seat.Bob, "Bob", "token", TimeProvider.System, TimeSpan.FromSeconds(90));
        forwarder.Attach(hostEnd, hostEnd.StartInbox());
        await using var raw = new Connection(link.B, TimeProvider.System, guardFloods: false);
        raw.StartInbox();
        for (var i = 0; i <= WireConstants.GuestFrameBudget; i++) raw.TrySend(new Ping());
        (await hostEnd.Closed.WaitAsync(TimeSpan.FromSeconds(10))).Should().Be(CloseReason.FloodGuard);
        (await HostForwarderTests.EndOf(host.SessionFor(Seat.Alice))).Outcome.Should().Be(GameOutcome.Won);
        forwarder.EndText.Should().Be("Bob left the game.");
    }

    [Fact]
    public async Task BadToken_IsRefused()
    {
        await using var host = TestHost.Listen(new HostSettings("Brett", "Burn"));
        var guest = await TestHost.Join(new Invite(host.TcpAddress().ToString(), host.TcpPort(), host.Code), "Sam", "Yawg");
        var socket = new System.Net.Sockets.TcpClient(host.TcpAddress().AddressFamily);
        await socket.ConnectAsync(host.TcpAddress(), host.TcpPort());
        var c = new Connection(socket.GetStream(), TimeProvider.System, guardFloods: false);
        var act = async () => await Handshake.OpenAsync(c, c.StartInbox(), new Resume("not-the-token", 0), TimeProvider.System, default);
        (await act.Should().ThrowAsync<OnlineRefusedException>()).Which.Reason.Should().Be(RefusalReason.BadToken);
        await guest.DisposeAsync();
    }

    [Fact]
    public async Task Resume_OverRealLoopbackTcp_GameCompletes()
    {
        await using var host = TestHost.Listen(new HostSettings("Brett", "Burn", Seed: 5));
        var guest = await TestHost.Join(new Invite(host.TcpAddress().ToString(), host.TcpPort(), host.Code), "Sam", "Yawg");
        var game = await host.GameStarted.WaitAsync(TimeSpan.FromSeconds(10));
        var a = TwoSeatGame.PlaySeatAsync(game.HostSession, new SimplePromptAnswerer(AnswerPolicy.Active));
        var b = await TwoSeatGame.PlaySeatAsync(guest, new SimplePromptAnswerer(AnswerPolicy.Active), afterAnswer: async n =>
        {
            if (n == 15) await guest.DropLink();
        });
        var alice = await a;
        alice.Problems.Concat(b.Problems).Should().BeEmpty();
        b.Ended!.FaultText.Should().BeNull();
        await guest.DisposeAsync();
    }
}
