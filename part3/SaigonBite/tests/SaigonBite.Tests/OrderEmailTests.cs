using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Data;
using SaigonBite.Data.Email;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Notifications;

namespace SaigonBite.Tests;

/// <summary>SMTP settings, code emails and the order email outbox (FR26 tracking by email for Foreign Tourists).</summary>
public sealed class EmailRulesTests
{
    [Theory(DisplayName = "T-249 email: reserved demo domains are never mailed; real addresses are masked on screen")]
    [InlineData("luan@gmail.com", true)]
    [InlineData("Student@TDTU.edu.vn", true)]
    [InlineData("tourist@example.com", false)]
    [InlineData("a@mail.example.org", false)]
    [InlineData("qa@example.test", false)]
    [InlineData("x@shop.invalid", false)]
    [InlineData("not-an-email", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Deliverable(string? address, bool expected) => Assert.Equal(expected, EmailAddresses.IsDeliverable(address));

    [Fact(DisplayName = "T-249 email: masking, SMTP settings completeness and order links")]
    public void MaskSettingsAndLinks()
    {
        Assert.Equal("l***n@gmail.com", EmailAddresses.Mask("luan@gmail.com"));
        Assert.Equal("a***@mail.vn", EmailAddresses.Mask("ab@mail.vn"));

        var settings = new SmtpSettings { Enabled = true, UserName = "sender@gmail.com", Password = "abcd efgh ijkl mnop" };
        Assert.True(settings.IsComplete);
        Assert.Equal("sender@gmail.com", settings.Sender);
        Assert.False(new SmtpSettings { Enabled = true, UserName = "sender@gmail.com" }.IsComplete);
        Assert.False(new SmtpSettings { Enabled = true, UserName = "sender", Password = "x" }.IsComplete);
        Assert.False(new SmtpSettings { Enabled = true, UserName = "sender@gmail.com", Password = "x", Port = 0 }.IsComplete);

        Assert.Null(settings.OrderLink(5));
        settings.PublicUrl = "https://saigonbite.example/some/path";
        Assert.Equal("https://saigonbite.example/Orders/Detail/5", settings.OrderLink(5));
        settings.PublicUrl = "javascript:alert(1)";
        Assert.Null(settings.OrderLink(5));
    }

    [Fact(DisplayName = "T-249 email: code emails carry the code in both languages and encode the HTML part")]
    public void CodeEmailsAreLocalized()
    {
        var en = CodeEmails.Build(new FixedText("en"), CodeEmails.Purpose.Registration, "123456", "t@mail.vn");
        Assert.Equal("t@mail.vn", en.To);
        Assert.Contains("123456", en.Subject);
        Assert.Contains("123456", en.TextBody);
        Assert.Contains("verify", en.TextBody);
        var vi = CodeEmails.Build(new FixedText("vi"), CodeEmails.Purpose.PasswordReset, "654321", "t@mail.vn");
        Assert.Contains("654321", vi.Subject);
        Assert.Contains("mật khẩu", vi.TextBody);
        Assert.Contains("654321", vi.HtmlBody);

        var order = OrderEmails.Placed(new PlacedMail(7, "<b>Ann</b>", "a@mail.vn", "Hub D1", PaymentMethod.PayPal, 205_000,
            "Hotel & Spa", [new LineMail("Phở bò", 2, 50_000)]), "a@mail.vn", null);
        Assert.Contains("205,000 VND", order.TextBody);
        Assert.Contains("&lt;b&gt;Ann&lt;/b&gt;", order.HtmlBody);
        Assert.DoesNotContain("<b>Ann</b>", order.HtmlBody);
    }

    [Fact(DisplayName = "T-254 NFR3 every English text has a Vietnamese translation and the reverse")]
    public void TextsHaveBothLanguages()
    {
        Assert.Empty(Texts.En.Keys.Except(Texts.Vi.Keys));
        Assert.Empty(Texts.Vi.Keys.Except(Texts.En.Keys));
    }

    private sealed class FixedText(string language) : ITextProvider
    {
        public string Language => language;
        public string this[string key] => Texts.Get(language, key);
        public string Money(decimal vnd) => vnd.ToString("N0");
        public string Percent(decimal fraction) => fraction.ToString("P1");
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class OrderEmailDispatcherTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-250 FR26 tourists get one email when an order is placed and one per customer-facing status; local customers get none")]
    public async Task SendsPlacedAndStatusEmails()
    {
        var w = await DbWorld.CreateAsync(fixture);
        var email = $"t{Guid.NewGuid():N}"[..12] + "@mail.vn";
        await AddTouristProfileAsync(w.TouristId, email);
        await using var db = fixture.CreateContext();
        await ResetCheckpointsAsync(db);
        var sender = new FakeSender();
        var clock = new PasswordResetTests.MutableClock { Now = DateTimeOffset.UtcNow.AddMinutes(1) };
        var dispatcher = new OrderEmailDispatcher(db, sender, clock,
            new SmtpSettings { PublicUrl = "https://saigonbite.example" });

        // the first run only records where to start, so switching email on never mails old orders
        Assert.Equal(new EmailDispatchResult(0, 0), await dispatcher.DispatchAsync());
        Assert.Empty(sender.Sent);

        var touristOrder = await w.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.PayPal, customerId: w.TouristId);
        var localOrder = await w.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.MoMo);
        await AddEventsAsync(touristOrder, w.KitchenId, (OrderStatus.Placed, OrderStatus.Confirmed),
            (OrderStatus.Confirmed, OrderStatus.Preparing), (OrderStatus.Preparing, OrderStatus.Ready));
        await AddEventsAsync(localOrder, w.KitchenId, (OrderStatus.Placed, OrderStatus.Confirmed));
        await AddEventsAsync(touristOrder, w.ShipperId, (OrderStatus.Ready, OrderStatus.OutForDelivery),
            (OrderStatus.OutForDelivery, OrderStatus.Delivered));

        var result = await dispatcher.DispatchAsync();
        Assert.Null(result.Error);
        Assert.Equal(4, result.Sent);
        Assert.All(sender.Sent, message => Assert.Equal(email, message.To));
        Assert.Equal(new[]
        {
            $"SaigonBite order #{touristOrder} received", $"SaigonBite order #{touristOrder} confirmed",
            $"SaigonBite order #{touristOrder} on the way", $"SaigonBite order #{touristOrder} delivered"
        }, sender.Sent.Select(message => message.Subject));
        Assert.Contains($"https://saigonbite.example/Orders/Detail/{touristOrder}", sender.Sent[0].TextBody);

        // nothing is sent twice
        Assert.Equal(0, (await dispatcher.DispatchAsync()).Sent);
        Assert.Equal(4, sender.Sent.Count);
    }

    [Fact(DisplayName = "T-251 an SMTP failure keeps the message for the next run; a skipped message and demo domains do not block others")]
    public async Task FailuresRetryAndSkip()
    {
        var w = await DbWorld.CreateAsync(fixture);
        var email = $"f{Guid.NewGuid():N}"[..12] + "@mail.vn";
        await AddTouristProfileAsync(w.TouristId, email);
        await using var db = fixture.CreateContext();
        await ResetCheckpointsAsync(db);
        var sender = new FakeSender { Fail = true };
        var clock = new PasswordResetTests.MutableClock { Now = DateTimeOffset.UtcNow.AddMinutes(1) };
        var dispatcher = new OrderEmailDispatcher(db, sender, clock);
        await dispatcher.DispatchAsync();

        var first = await w.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.Cod, customerId: w.TouristId);
        var second = await w.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.Cod, customerId: w.TouristId);

        var failed = await dispatcher.DispatchAsync();
        Assert.Equal($"order:{first}", failed.FailedKey);
        Assert.NotNull(failed.Error);
        Assert.Equal($"order:{first}", (await dispatcher.DispatchAsync()).FailedKey);   // not advanced: retried

        sender.Fail = false;
        var skipped = await dispatcher.DispatchAsync(skipKey: $"order:{first}");
        Assert.Null(skipped.Error);
        Assert.Equal($"SaigonBite order #{second} received", Assert.Single(sender.Sent).Subject);

        // a seeded demo address on a reserved domain is never mailed
        await using (var edit = fixture.CreateContext())
            await edit.TouristProfiles.Where(p => p.UserId == w.TouristId)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Email, "tourist@example.com"));
        var demo = await w.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.Cod, customerId: w.TouristId);
        var demoRun = await dispatcher.DispatchAsync();
        Assert.Equal(0, demoRun.Sent);
        Assert.True(demoRun.Skipped >= 1);
        Assert.Single(sender.Sent);
        Assert.Equal(demo.ToString(), await db.Settings.Where(s => s.Key == OrderEmailDispatcher.OrderCheckpointKey)
            .Select(s => s.Value).SingleAsync());
    }

    [Fact(DisplayName = "T-251 a cancellation email states the reason and the refund of an online payment")]
    public async Task CancellationMentionsReasonAndRefund()
    {
        var w = await DbWorld.CreateAsync(fixture);
        var email = $"c{Guid.NewGuid():N}"[..12] + "@mail.vn";
        await AddTouristProfileAsync(w.TouristId, email);
        await using var db = fixture.CreateContext();
        await ResetCheckpointsAsync(db);
        var sender = new FakeSender();
        var dispatcher = new OrderEmailDispatcher(db, sender,
            new PasswordResetTests.MutableClock { Now = DateTimeOffset.UtcNow.AddMinutes(1) });
        await dispatcher.DispatchAsync();

        var order = await w.NewOrderAsync(fixture, OrderStatus.Cancelled, PaymentMethod.ApplePay, customerId: w.TouristId);
        await using (var history = fixture.CreateContext())
        {
            history.StateHistory.Add(new StateHistory { OrderId = order, ActorId = w.KitchenId, ActorRole = UserRole.KitchenStaff,
                From = OrderStatus.Placed, To = OrderStatus.Cancelled, Reason = "Out of rice noodles", AtUtc = DateTime.UtcNow.AddSeconds(-30) });
            await history.SaveChangesAsync();
        }

        await dispatcher.DispatchAsync();
        var cancelled = Assert.Single(sender.Sent, m => m.Subject == $"SaigonBite order #{order} cancelled");
        Assert.Contains("Reason: Out of rice noodles", cancelled.TextBody);
        Assert.Contains("refunded in full", cancelled.TextBody);
        Assert.Contains("Out of rice noodles", cancelled.HtmlBody);
    }

    private async Task AddTouristProfileAsync(int userId, string email)
    {
        await using var db = fixture.CreateContext();
        db.TouristProfiles.Add(new TouristProfile
        {
            UserId = userId, PassportNo = PasswordResetTests.UniquePassport(), Nationality = "Japan", Email = email, EmailVerified = true
        });
        await db.SaveChangesAsync();
    }

    private async Task AddEventsAsync(int orderId, int actorId, params (OrderStatus From, OrderStatus To)[] steps)
    {
        await using var db = fixture.CreateContext();
        var role = await db.Users.Where(u => u.UserId == actorId).Select(u => u.Role).SingleAsync();
        var at = DateTime.UtcNow.AddSeconds(-30);
        foreach (var (from, to) in steps)
            db.StateHistory.Add(new StateHistory { OrderId = orderId, ActorId = actorId, ActorRole = role, From = from, To = to, AtUtc = at });
        await db.SaveChangesAsync();
    }

    private static Task ResetCheckpointsAsync(SaigonBiteDbContext db) =>
        db.Settings.Where(s => s.Key == OrderEmailDispatcher.OrderCheckpointKey || s.Key == OrderEmailDispatcher.EventCheckpointKey)
            .ExecuteDeleteAsync();

    private sealed class FakeSender : IEmailSender
    {
        public bool Fail { get; set; }
        public List<EmailMessage> Sent { get; } = [];
        public bool Enabled => true;

        public Task SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            if (Fail) throw new System.Net.Mail.SmtpException("Simulated SMTP outage");
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
