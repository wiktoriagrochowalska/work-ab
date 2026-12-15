# REZ-101: Mapa wpływu zmiany początku tygodnia

Analiza tylko do odczytu. Nie zmieniono kodu ani testów. Ścieżki są względem `repos/`.

## Zakres i ograniczenia

- Nowy początek tygodnia (reguła finansowa) jest nadal nieznany. Plan (`rezerwo-app/.plans/REZ-101.md`, sekcja „Otwarte pytanie”) zostawia to pytanie otwarte, a `rezerwo-app/AGENTS.md` pozwala odpowiedzieć na nie tylko przez OpenWiki MCP po prośbie uczestnika. Nie sięgałem do OpenWiki, historii Gita ani danych `.docker`. Mapa pokazuje więc, **gdzie** zmiana ma znaczenie, a nie **jakie** będą nowe granice.
- Nie uruchamiałem testów. W środowisku brak `pytest`, a .NET i Playwright nie były w zakresie zadania.
- Nie dekompilowałem `api/lib/Rezerwo.Finance.Weeks.dll`. Jego zachowanie znam tylko z miejsc użycia.

## Ustalenia (potwierdzone w kodzie)

### rezerwo-app

| Plik | Symbol | Co robi dziś | Skutek zmiany początku tygodnia |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:13-44` | `RoomsController.List` | Zwraca `Room` bez żadnego licznika i bez `TimeProvider`. Strefy biura nie pobiera (`RoomRow` ma tylko pola sali). | Tu powstaje nowa funkcja z REZ-101. To jedyne miejsce, gdzie nowy początek tygodnia trafia do odpowiedzi `GET /rooms`. Wymaga dołączenia `offices.time_zone` i wstrzyknięcia `TimeProvider`. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:46-75` | `RoomsController.Availability` | Używa `FinanceWeek.LocalDay(localStart, zone)` i `FinanceWeek.FollowingMidnightUtc(day, zone)` do wyznaczenia **jednej doby** dostępności. | Plan zabrania zmian w odpowiedziach o dostępności. Skutek: jeśli reguła tygodnia zostanie zmieniona wewnątrz `FinanceWeek` (DLL), ta trasa zmieni się razem z nią, mimo że dotyczy doby. Wymaga sprawdzenia przed implementacją (patrz przypuszczenia). |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `OccupancyWindow.ForOffice` | Liczy granice tygodnia (poniedziałek 00:00 → +7 dni) w strefie biura: `(7 + DayOfWeek - Monday) % 7`. | Twardo zakodowany poniedziałek. Przy innym początku tygodnia daje inne granice niż nowa reguła. Nie jest używany w kodzie produkcyjnym (tylko w teście), ale jest najbliższym kandydatem do ponownego użycia w REZ-101 i wtedy odziedziczyłby poniedziałek. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10-17` | `Office_local_midnight_rotates_the_bucket` | Asercje na `2026-12-13T23:00:00Z` jako początek tygodnia w Warszawie. | Test zawiedzie, jeśli `OccupancyWindow` zostanie dostosowany do nowego początku. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-11` | `OccupancyCacheKey.ForOffice`, `Epoch` | Klucz zakładki tygodniowej z epoki `2025-01-06` (poniedziałek), kroki po 7 dni. | Twardo zakodowany poniedziałek. Nie ma wywołań w kodzie ani w testach, więc dziś bez skutku. Jeśli zostanie podpięty, zmiana początku tygodnia zmieni klucze i unieważni cache. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `BookingExportKey.Build` | Klucz eksportu `{officeId}/{rok ISO}/P{numer tygodnia ISO}`, tydzień ISO zaczyna się w poniedziałek. | Zależy od tygodnia ISO. Zmiana początku tygodnia na inny dzień rozjedzie numery `Pxx` z nowym tygodniem. Nie ma wywołań w kodzie ani w testach. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `RecurrenceSlot.NextWeeklyOccurrence` | `AddDays(7)` od poprzedniego wystąpienia. | **Bez skutku.** Powtarzanie co tydzień nie zależy od granicy tygodnia. Nie dotykać. |
| `api/src/Rezerwo.Api/Billing/BillingService.cs:70-73, 100-102` | `FindCenters`, `LoadBookings` | Rozliczenie **miesięczne** (`strftime('%Y-%m', starts_at_utc)`). | Bez skutku. Rozliczenie jest po miesiącach, nie po tygodniach. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Rekord odpowiedzi `GET /rooms` bez pola licznika. | REZ-101 dodaje pole. Nazwa pola jest sprzeczna między źródłami (patrz niżej). |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:15-17` | `ApiFactory.Clock` | Domyślny zegar `2026-12-01T09:00:00Z`. | Testy nowej reguły muszą ustawić zegar przez `Clock.AdjustTime`. Domyślna data nie pada w tym samym tygodniu co daty z innych testów (zob. `rezerwo-e2e`, `rezerwo-reports`). |
| `web/apps/admin/components/occupancy-caption.ts:7-13` | `occupancyCaption` | Podpis zakresu tygodnia: poniedziałek jako początek (`(getUTCDay() + 6) % 7`), koniec +6 dni. | Twardo zakodowany poniedziałek w interfejsie. Interfejs jest poza zakresem REZ-101, ale po zmianie reguły pokaże inny zakres niż API. |
| `web/packages/date-utils/src/index.ts` | `toOfficeDate`, `todayIso` | Przeliczanie na datę kalendarzową biura. Nie wyznacza granic tygodnia. | Bez skutku bezpośredniego. |

### rezerwo-e2e

| Plik | Symbol | Skutek |
|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts:13-22` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | **Prawdopodobne pęknięcie przy dodaniu pola.** Asercja `toEqual` na dokładnej, posortowanej liście 7 kluczy (`capacity`, `equipment`, `hourly_rate_minor`, `id`, `is_active`, `name`, `office_id`). Dodanie licznika do `Room` zepsuje ten test, o ile ustawiono `REZERWO_API_URL` (w przeciwnym razie projekt `api` nie istnieje, `playwright.config.ts:24-26`). To skutek dodania pola, a nie samego początku tygodnia. |
| `rezerwo-e2e/tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Dane: początek tygodnia jako `2026-12-13T23:00:00Z` (poniedziałek 00:00 w Warszawie), pole `bookings_in_week`. Żaden plik w `tests/` ich nie importuje, więc dziś nie wpływają na wyniki. Zakodowały poniedziałek. |
| `rezerwo-e2e/tests/fixtures/dashboard-calendar.ts` | `dashboardCalendar` | `firstDayOfWeek: 1`, `endDateInclusive: true`. Nieużywany. Zakodowany poniedziałek i inna konwencja końca zakresu niż w planie (koniec wyłączny). |
| `rezerwo-e2e/tests/fixtures/admin-kpi.json` | `summaryGroups`, `nextGroupAt` | Etykiety `2026-P52/P53`, `2027-P01`, zmiana grupy `2027-01-04T00:00:00+01:00` (poniedziałek). Nieużywany. Zależy od tygodni ISO. |
| `rezerwo-e2e/tests/fixtures/finance-csv.ts` | `financeCsv` | `occupancy-2026-12-07.csv`, `requestedDate: 2026-12-10` → wiersz z datą `2026-12-07` (poniedziałek). Nieużywany. Zakodowany poniedziałek. |
| `rezerwo-e2e/tests/fixtures/recurring-booking.ts` | `weeklySeries` | Serie co 7 dni od `2026-12-09`. Nieużywany, bez zależności od początku tygodnia. |
| `rezerwo-e2e/tests/booking.spec.ts`, `admin-rooms.spec.ts` | — | Nie odwołują się do fixture’ów ani granic tygodnia (brak importów z `fixtures/`). Bez skutku. |

### rezerwo-reports

| Plik | Symbol | Skutek |
|---|---|---|
| `rezerwo-reports/definicje.md` (sekcje „Week”, „Bookings in a week”, „Field name…”) | definicja metryki | Źródło prawdy dla raportów: tydzień od poniedziałku 00:00 do końca niedzieli, w strefie biura. Dokument stwierdza, że inne systemy mają dawać te same wyniki, i podaje nazwę pola `bookings_in_week`. Zmiana początku tygodnia wymaga zmiany tej definicji. |
| `rezerwo-reports/raport_tygodniowy.py:23-28` | `_week_bounds` | `monday = local_day - timedelta(days=local_day.weekday())`. Twardy poniedziałek, koniec wyłączny. **Główny punkt wpływu w tym repo.** |
| `rezerwo-reports/raport_tygodniowy.py:41-69` | `rows_for_report` | Dla każdego biura osobno wyznacza dzień lokalny i granice. Wynik wprost zależy od `_week_bounds`. |
| `rezerwo-reports/raport_tygodniowy.py:72-74` | `rows_as_json` | Eksportuje `bookings_in_week`. Nazwa pola nie zależy od początku tygodnia. |
| `rezerwo-reports/tests/test_raport.py:43-54, 57-62, 65-75, 91-98` | `test_report_shows_new_week_at_0030_on_monday_office_time`, `test_report_uses_starts_not_created_at`, `test_boundary_and_dst_week_end_are_local_boundaries`, `test_json_export_uses_bookings_in_week` | Asercje na poniedziałkowych granicach (`2026-12-13T22:59:59Z`/`23:00:00Z`, `2026-12-07`, `2026-12-14`, zmiana czasu `2026-03-29`). Pękną, jeśli `_week_bounds` zostanie dostosowany do nowej reguły. |
| `rezerwo-reports/exports/finance_partition.py:4-6` | `_EPOCH`, `partition_key` | Epoka `2025-01-06` (poniedziałek), przedział `(day - _EPOCH).days // 7`. Bez strefy biura. |
| `rezerwo-reports/tests/test_export_contract.py:6-8` | `test_first_batch_after_holiday_rotates_partition` | Asercje: `2025-01-12` → `period=0000`, `2025-01-13` → `period=0001`. Pęknie po zmianie epoki lub początku tygodnia. Jedyny test w `exports/`. |
| `rezerwo-reports/sql/manager_digest.sql:1-8` | CTE `cutoff` | Poniedziałek z `strftime('%w') + 6) % 7`, okno +7 dni. Brak wywołań w kodzie ani w testach. |
| `rezerwo-reports/sql/office_utilization.sql:3` | `date_trunc('week', …)` | `date_trunc('week')` w PostgreSQL to poniedziałek (ISO). Inny dialekt niż reszta (SQLite). Brak wywołań. |
| `rezerwo-reports/sql/room_history.sql:3` | `strftime('%Y-P%W', …)` | `%W` w SQLite to tydzień liczony od poniedziałku. Etykiety `Pxx` zmienią znaczenie. Brak wywołań. |
| `rezerwo-reports/sql/data_freshness.sql:3`, `exports/rolling_activity.py:4-5` | `-7 days`, `last_week_activity` | Okno **kroczące** 7 dni, nie tydzień kalendarzowy. **Bez skutku.** Nie dotykać. |

## Sprzeczności między źródłami (ustalone)

1. **Nazwa pola.** Plan REZ-101 i `.plans/REZ-101-changes.md` używają `weekly_booking_count`. `rezerwo-reports/definicje.md` (sekcja „Field name in other systems”) wymaga `bookings_in_week` i `raport_tygodniowy.py --json` już tak go nazywa. Fixture `occupancy-response.ts` także używa `bookings_in_week`. To decyzja do podjęcia przed implementacją.
2. **Koniec zakresu.** Plan: koniec tygodnia wyłączny. `dashboardCalendar.endDateInclusive: true` w fixture e2e sugeruje konwencję włącznie. Fixture nie jest używany, więc nie wpływa na testy. Skutek tylko, jeśli ktoś go użyje.
3. **Reguła vs. kod.** `definicje.md` mówi o tygodniu od poniedziałku. Plan nazywa regułę „tygodniem finansowym” i zakłada, że może się różnić. Jeśli tydzień finansowy ≠ poniedziałek, definicja w `definicje.md` i `_week_bounds` będą rozbieżne z API.
4. **Kroki planu a nazwa API.** Plan w kroku 2 opisuje `FinanceWeek.LocalDay(now, zone)` jako zwracające „chwilę w UTC typu `DateTime`”. Kod w `RoomsController.cs:61` wywołuje tę metodę z `DateTimeOffset` i strefą, a wynik przekazuje do `FollowingMidnightUtc` jako **dobę**. Nazwa i użycie sugerują dzień lokalny, nie początek tygodnia (to przypuszczenie, zob. niżej).

## Przypuszczenia (niepotwierdzone)

1. `FinanceWeek.LocalDay` może zwracać północ lokalnej doby w UTC, a nie początek tygodnia. Wtedy plan nie ma gotowej funkcji wyznaczającej tydzień i trzeba ją dopisać lub użyć innej metody z DLL. Do sprawdzenia przez dekompilację DLL albo przez narzędzie LSP z `../../AGENTS.md` (po prośbie uczestnika).
2. Jeśli reguła tygodnia siedzi w `Rezerwo.Finance.Weeks.dll`, zmiana jej wersji zmieni też `Availability` bez zmiany kodu aplikacji. Wymaga sprawdzenia, czy DLL jest wersjonowana i co dokładnie eksportuje.
3. Martwe lub nieużywane symbole (`OccupancyCacheKey`, `BookingExportKey`, trzy pliki w `sql/`, fixture’y e2e) mogą być wywoływane poza tym checkoutem (np. przez harmonogramy, inne usługi). W tym repo nie znalazłem wywołań (przeszukałem `api`, `web/apps`, `web/packages`, `rezerwo-reports`), ale to nie dowodzi, że są nieużywane.
4. `sql/office_utilization.sql` używa składni PostgreSQL (`AT TIME ZONE`, `date_trunc`, `::date`), więc prawdopodobnie jest wykonywane na innym silniku niż SQLite z `raport_tygodniowy.py`. Nie ustaliłem, gdzie.
5. Jeśli nowy początek tygodnia nie przypada w poniedziałek, `BookingExportKey` (tydzień ISO) i `room_history.sql` (`%W`) dadzą etykiety niezgodne z nową regułą. Jeśli przypada w poniedziałek (tylko inny moment lub strefa), wpływ ogranicza się do `FinanceWeek` i definicji.
6. Plan wymaga strefy biura dla Warszawy i Lizbony. Nie sprawdzałem, czy dane testowe (`api/db/migrations`, seed) zawierają oba biura. README e2e wspomina o obu.

## Podsumowanie

- **Bezpośrednio zależą od początku tygodnia:** `OccupancyWindow.ForOffice` i jego test, `occupancyCaption`, `_week_bounds` w raporcie i 4 jego testy, `finance_partition.partition_key` i test, `definicje.md`.
- **Zależą pośrednio (etykiety ISO/`%W`):** `BookingExportKey`, `room_history.sql`, `manager_digest.sql`, `office_utilization.sql`, `OccupancyCacheKey`. Żaden z nich nie ma wywołań w tym checkoucie.
- **Pęknie przy dodaniu pola (niezależnie od reguły):** `rezerwo-e2e/tests/api-rooms.spec.ts`, o ile uruchomiono go z `REZERWO_API_URL`.
- **Nie dotyczy:** `RecurrenceSlot`, `BillingService` (miesiąc), `data_freshness.sql` i `rolling_activity.py` (okno kroczące).
- **Do rozstrzygnięcia przed implementacją:** nowa reguła tygodnia (OpenWiki, na prośbę uczestnika), nazwa pola (`weekly_booking_count` czy `bookings_in_week`), zachowanie `FinanceWeek.LocalDay`.
