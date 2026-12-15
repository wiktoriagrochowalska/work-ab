using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

[ApiController, Route("rooms")]
public class RoomsController(Db db, TimeProvider time) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<Room>> List(
        [FromQuery] int? officeId,
        [FromQuery] string? equipment
    )
    {
        await using var c = db.Open();
        var rows = await c.QueryAsync<RoomRow>(
            "SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,"
                + "o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id "
                + "WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1",
            new { officeId }
        );
        var roomRows = rows.ToList();
        var counts = new Dictionary<int, int>();
        var now = time.GetUtcNow();
        foreach (var office in roomRows.GroupBy(r => (r.office_id, r.time_zone)))
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(office.Key.time_zone);
            // Finance week: Monday 06:00 to next Monday 06:00 office local time. Shifting by -6 h
            // assigns Monday before 06:00 to the previous week. Bounds are local; convert separately.
            var (localStart, localEnd) = FinanceWeek.Bounds(
                FinanceWeek.LocalDay(now.AddHours(-6), zone),
                zone
            );
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, zone);
            var endUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone);
            var grouped = await c.QueryAsync<(int room_id, int n)>(
                "SELECT room_id, COUNT(*) AS n FROM bookings WHERE status='confirmed' "
                    + "AND starts_at_utc >= @startUtc AND starts_at_utc < @endUtc "
                    + "AND room_id IN (SELECT id FROM rooms WHERE office_id=@officeId) "
                    + "GROUP BY room_id",
                new { startUtc, endUtc, officeId = office.Key.office_id }
            );
            foreach (var g in grouped)
                counts[g.room_id] = g.n;
        }
        return roomRows.Select(r => new
            {
                r,
                Equipment = JsonSerializer.Deserialize<string[]>(r.equipment ?? "[]")
                    ?? Array.Empty<string>(),
            })
            .Where(r =>
                equipment is null
                || r.Equipment.Contains(equipment, StringComparer.OrdinalIgnoreCase)
            )
            .Select(r => new Room(
                r.r.id,
                r.r.office_id,
                r.r.name,
                r.r.capacity,
                r.r.hourly_rate_minor,
                r.Equipment.Length > 0 ? r.Equipment : null,
                r.r.is_active != 0,
                counts.GetValueOrDefault(r.r.id)
            ));
    }

    [HttpGet("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, [FromQuery] DateOnly date)
    {
        await using var c = db.Open();
        var zoneId = await c.ExecuteScalarAsync<string>(
            "SELECT o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE r.id=@id",
            new { id }
        );
        if (zoneId is null)
            return new NotFoundResult();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var localStart = new DateTimeOffset(
            date.ToDateTime(TimeOnly.MinValue),
            zone.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue))
        ).ToUniversalTime();
        var day = FinanceWeek.LocalDay(localStart, zone);
        var localEnd = FinanceWeek.FollowingMidnightUtc(day, zone);
        var rows = await c.QueryAsync<object>(
            "SELECT starts_at_utc startsAtUtc,ends_at_utc endsAtUtc FROM bookings "
                + "WHERE room_id=@id AND status='confirmed' AND starts_at_utc < @end "
                + "AND ends_at_utc > @start ORDER BY starts_at_utc",
            new
            {
                id,
                start = localStart.UtcDateTime,
                end = localEnd.UtcDateTime,
            }
        );
        return Ok(rows);
    }
}

file sealed record RoomRow(
    int id,
    int office_id,
    string name,
    int capacity,
    int hourly_rate_minor,
    string? equipment,
    int is_active,
    string time_zone
);
