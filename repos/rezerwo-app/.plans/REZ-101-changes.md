# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.
Reguła tygodnia: OpenWiki `openwiki/week-policy.md`, sekcja `finance-week` (poniedziałek 06:00 czasu lokalnego biura do następnego poniedziałku 06:00, koniec wyłącznie).

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura (`offices.time_zone`) przez projekcję `RoomRow`. Dla każdej strefy wyznacz granice tygodnia w UTC według reguły z wiki, krokami z `.plans/REZ-101.md`. Nie używaj `FinanceWeek.LocalDay` jako chwili UTC, bo zwraca `DateOnly`. Nie używaj też `OccupancyWindow`, bo liczy od północy. Zlicz rezerwacje `confirmed` z `start <= starts_at_utc < end`. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Ustaw stały zegar na `2026-11-30T05:30:00Z`. Wtedy Warszawa ma tydzień `[2026-11-30T05:00Z, 2026-12-07T05:00Z)`, a Lizbona `[2026-11-23T06:00Z, 2026-11-30T06:00Z)`. Wstaw rezerwacje bezpośrednio w SQLite i sprawdź obie granice tygodnia w obu biurach, rezerwację zaczętą przed tygodniem, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
