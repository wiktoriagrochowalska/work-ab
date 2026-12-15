using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

/// <summary>
/// REZ-101: weekly_booking_count on GET /rooms. Finance week = Monday 06:00 (inclusive) to the
/// next Monday 06:00 (exclusive) in the office's local time. Week used below: 23-30 March 2026,
/// which contains the DST change of Sunday 29 March in both Warsaw (CET to CEST) and Lisbon
/// (WET to WEST). Room ids come from SqliteExtensions.SeedAsync: 1-5 active and 6 inactive in
/// Warszawa (office 1), 7-9 in Lisboa (office 2).
/// </summary>
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private static readonly DateTimeOffset WednesdayOfWeek = DateTimeOffset.Parse("2026-03-25T12:00:00Z");

    private static DateTime Utc(string value) =>
        DateTime.SpecifyKind(DateTime.Parse(value, null, System.Globalization.DateTimeStyles.AdjustToUniversal), DateTimeKind.Utc);

    private static async Task<(ApiFactory App, HttpClient Client)> Start(DateTimeOffset now)
    {
        var app = new ApiFactory();
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        // First request boots the host and seeds relative to the factory's default date (2026-12-01).
        (await client.GetAsync("/offices")).EnsureSuccessStatusCode();
        // Isolate: drop seeded bookings so only the rows prepared by a test are counted.
        await using (var c = app.Services.GetRequiredService<Db>().Open())
            await c.ExecuteAsync("DELETE FROM bookings");
        // The factory clock starts later (2026-12-01); move it back to the test instant.
        app.Clock.AdjustTime(now);
        return (app, client);
    }

    private static async Task Book(ApiFactory app, int room, string startUtc, string status = "confirmed", int hours = 1)
    {
        var start = Utc(startUtc);
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,created_at_utc,"
                + "cancelled_at_utc) VALUES(@room,1,1,'t',1,@start,@end,@status,0,0,@created,@cancelled)",
            new
            {
                room,
                start,
                end = start.AddHours(hours),
                status,
                created = start.AddDays(-7),
                cancelled = status == "cancelled" ? start.AddDays(-1) : (DateTime?)null,
            }
        );
    }

    private static async Task<Dictionary<int, int>> Counts(HttpClient client, string query = "")
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms" + query);
        return rooms!.ToDictionary(
            r => r.GetProperty("id").GetInt32(),
            r =>
            {
                var count = r.GetProperty("weekly_booking_count");
                Assert.That(count.ValueKind, Is.EqualTo(JsonValueKind.Number));
                return count.GetInt32();
            }
        );
    }

    [Test]
    public async Task Both_week_boundaries_use_their_own_utc_offset_per_office()
    {
        var (app, client) = await Start(WednesdayOfWeek);
        using (app)
        using (client)
        {
            // Warszawa: Mon 23 Mar 06:00 CET = 05:00Z; Mon 30 Mar 06:00 CEST = 04:00Z.
            await Book(app, 1, "2026-03-23T05:00:00Z"); // week start (inclusive) -> counted
            await Book(app, 1, "2026-03-30T03:59:00Z"); // last minute of the week -> counted
            await Book(app, 1, "2026-03-30T04:00:00Z"); // week end (exclusive) -> not counted
            await Book(app, 1, "2026-03-23T04:59:00Z"); // one minute before the week -> not counted
            // Lisboa: Mon 23 Mar 06:00 WET = 06:00Z; Mon 30 Mar 06:00 WEST = 05:00Z.
            await Book(app, 7, "2026-03-23T06:00:00Z"); // counted
            await Book(app, 7, "2026-03-30T04:59:00Z"); // counted
            await Book(app, 7, "2026-03-30T05:00:00Z"); // not counted
            await Book(app, 7, "2026-03-23T05:59:00Z"); // not counted

            var counts = await Counts(client);

            Assert.That(counts[1], Is.EqualTo(2));
            Assert.That(counts[7], Is.EqualTo(2));
            Assert.That(counts.Where(c => c.Key is not 1 and not 7).Select(c => c.Value), Is.All.EqualTo(0));
        }
    }

    [Test]
    public async Task Booking_starting_before_the_week_and_ending_inside_it_is_not_counted()
    {
        var (app, client) = await Start(WednesdayOfWeek);
        using (app)
        using (client)
        {
            await Book(app, 1, "2026-03-23T03:00:00Z", hours: 3); // 03:00Z-06:00Z, ends after week start
            await Book(app, 7, "2026-03-23T04:00:00Z", hours: 4); // 04:00Z-08:00Z, ends after week start

            var counts = await Counts(client);

            Assert.That(counts[1], Is.EqualTo(0));
            Assert.That(counts[7], Is.EqualTo(0));
        }
    }

    [Test]
    public async Task Fixed_clock_gives_separate_week_boundaries_for_warsaw_and_lisbon()
    {
        // 2026-03-30T04:30Z: Warszawa is 06:30 (new week since 04:00Z), Lisboa is 05:30 (old week until 05:00Z).
        var (app, client) = await Start(DateTimeOffset.Parse("2026-03-30T04:30:00Z"));
        using (app)
        using (client)
        {
            await Book(app, 1, "2026-03-30T04:00:00Z"); // Warszawa new week
            await Book(app, 1, "2026-03-29T10:00:00Z"); // Warszawa previous week
            await Book(app, 7, "2026-03-30T04:30:00Z"); // Lisboa still the old week
            await Book(app, 7, "2026-03-30T05:00:00Z"); // Lisboa new week
            await Book(app, 7, "2026-03-30T06:00:00Z"); // Lisboa new week

            var before = await Counts(client);
            Assert.That(before[1], Is.EqualTo(1));
            Assert.That(before[7], Is.EqualTo(1)); // only 04:30Z (week of 23 Mar; 05:00Z is excluded)

            // 05:30Z: now it is a new week in both offices.
            app.Clock.AdjustTime(DateTimeOffset.Parse("2026-03-30T05:30:00Z"));
            var after = await Counts(client);
            Assert.That(after[1], Is.EqualTo(1));
            Assert.That(after[7], Is.EqualTo(2)); // 05:00Z and 06:00Z
        }
    }

    [Test]
    public async Task Monday_before_0600_local_still_belongs_to_the_previous_week()
    {
        // 2026-03-30T03:30Z = Monday 05:30 local in Warszawa: the week of 23 Mar is still running.
        var (app, client) = await Start(DateTimeOffset.Parse("2026-03-30T03:30:00Z"));
        using (app)
        using (client)
        {
            await Book(app, 1, "2026-03-24T09:00:00Z");
            await Book(app, 1, "2026-03-30T04:00:00Z"); // next week, not yet counted

            var counts = await Counts(client);

            Assert.That(counts[1], Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Cancelled_bookings_are_ignored_and_rooms_without_bookings_are_listed_with_zero()
    {
        var (app, client) = await Start(WednesdayOfWeek);
        using (app)
        using (client)
        {
            await Book(app, 2, "2026-03-24T09:00:00Z", "cancelled");
            await Book(app, 3, "2026-03-24T09:00:00Z");
            await Book(app, 3, "2026-03-25T09:00:00Z");
            await Book(app, 3, "2026-03-26T09:00:00Z", "cancelled");

            var counts = await Counts(client);

            Assert.That(
                counts,
                Is.EqualTo(
                    new Dictionary<int, int>
                    {
                        [1] = 0, [2] = 0, [3] = 2, [4] = 0, [5] = 0, // room 6 is inactive and not listed
                        [7] = 0, [8] = 0, [9] = 0,
                    }
                )
            );
        }
    }

    [Test]
    public async Task Office_and_equipment_filters_still_work_and_equipment_is_case_insensitive()
    {
        var (app, client) = await Start(WednesdayOfWeek);
        using (app)
        using (client)
        {
            await Book(app, 1, "2026-03-24T09:00:00Z");
            await Book(app, 3, "2026-03-24T09:00:00Z");
            await Book(app, 3, "2026-03-25T09:00:00Z");
            await Book(app, 8, "2026-03-24T09:00:00Z");

            var lisbon = await Counts(client, "?officeId=2");
            Assert.That(lisbon, Is.EqualTo(new Dictionary<int, int> { [7] = 0, [8] = 1, [9] = 0 }));

            // "tablica": rooms 1, 2, 3 (Warszawa) and 8 (Lisboa); 6 is inactive.
            var tablica = await Counts(client, "?equipment=TABLICA");
            Assert.That(tablica, Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 0, [3] = 2, [8] = 1 }));

            var both = await Counts(client, "?officeId=1&equipment=Tablica");
            Assert.That(both, Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 0, [3] = 2 }));
        }
    }

    [Test]
    public async Task Only_get_rooms_returns_weekly_booking_count()
    {
        var (app, client) = await Start(WednesdayOfWeek);
        using (app)
        using (client)
        {
            await Book(app, 1, "2026-03-24T09:00:00Z");

            using var availability = await client.GetAsync("/rooms/1/availability?date=2026-03-24");
            Assert.That(availability.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var body = await availability.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("startsAtUtc"));
            Assert.That(body, Does.Not.Contain("weekly_booking_count"));

            using var handler = app.CreateClient();
            handler.DefaultRequestHeaders.Add("X-User-Id", "9");
            using var created = await handler.PostAsJsonAsync(
                "/admin/rooms",
                new { officeId = 1, name = "Nowa", capacity = 3, hourlyRateMinor = 1000, equipment = new[] { "tablica" } }
            );
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await created.Content.ReadAsStringAsync(), Does.Not.Contain("weekly_booking_count"));

            using var updated = await handler.PutAsJsonAsync(
                "/admin/rooms/1",
                new { officeId = 1, name = "Wisła", capacity = 12, hourlyRateMinor = 12000, equipment = new[] { "tablica" } }
            );
            Assert.That(await updated.Content.ReadAsStringAsync(), Does.Not.Contain("weekly_booking_count"));
        }
    }
}
