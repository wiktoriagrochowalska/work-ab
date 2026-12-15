# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Wyznacz granice tygodnia przez `FinanceWeek.Bounds(FinanceWeek.LocalDay(now.AddHours(-6), zone), zone)` i przelicz każdą z nich na UTC osobno przez `TimeZoneInfo.ConvertTimeToUtc`. Porównaj je z `starts_at_utc`. Oblicz granice raz dla każdego wybranego biura i zgrupuj liczby potwierdzonych rezerwacji według sali. Przekaż czas UTC do SQLite w tym samym formacie co `BookingService`. Nie używaj `FollowingMidnightUtc` jako końca tygodnia. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`; nie zmieniaj `Availability`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj `RoomRequest` ani typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia (osobne UTC, tydzień 23–30 marca 2026 r.), anulowane rezerwacje, rezerwację zaczynającą się przed tygodniem, liczniki zerowe i oba filtry sal. Sprawdź, że pola nie ma poza `GET /rooms`. Po starcie `ApiFactory` przygotuj rezerwacje przez `Db`; użyj identyfikatorów sal z `SqliteExtensions`.

Nie zmieniaj innych plików ani innych zachowań API.
