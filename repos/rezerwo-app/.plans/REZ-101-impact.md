# REZ-101: Mapa wpływu zmiany początku tygodnia

Analiza tylko do odczytu. Nie zmieniono kodu ani testów. Ścieżki są względem `repos/`.

## Zakres, metoda i ograniczenia

- Zmiana: tydzień finansowy zaczyna się w poniedziałek o 06:00 czasu lokalnego biura (włącznie) i kończy następnego poniedziałku o 06:00 (wyłącznie), osobno dla każdego biura. Reguła pochodzi z `rezerwo-app/.plans/REZ-101.md` (źródło tam: OpenWiki `week-policy.md`, sekcja `finance-week`). W tej analizie nie sięgano do OpenWiki, więc reguły nie weryfikowano niezależnie.
- Dodatkowo: nowe pole `weekly_booking_count` w `Room` zwracanym przez `GET /rooms`.
- Każde z trzech repozytoriów przejrzał osobny subagent (model haiku). Wskazane przez nich pliki i symbole sprawdziłem wyrywkowo (`_week_bounds`, `rows_for_report`, `api-rooms.spec.ts`, `RoomsController.List`, brak wywołań `OccupancyWindow`/`OccupancyCacheKey`/`BookingExportKey`/`occupancyCaption`/`ledgerBucket`/`partition_key` poza testami). Resztę przejęto z raportów.
- Nie uruchamiano testów (ani `dotnet`, `pytest`, Playwright). Wyniki testów podane jako „po zmianie” są wyliczone ręcznie z treści testów.
- Nie dekompilowano `api/lib/Rezerwo.Finance.Weeks.dll`. Jego zachowanie znamy tylko z planu, z `AGENTS.md` i z miejsc użycia.
- Nie czytano `.env*`, `*.db` ani `backup/`.
- Ten plik zastępuje wcześniejszą wersję (commit `0da9992`), która zakładała, że reguła tygodnia jest nieznana, i miała nieaktualny opis `FinanceWeek.LocalDay` (plan mówi: zwraca `DateOnly`).

Etykiety: **USTALENIE** = potwierdzone przeczytanym kodem lub dokumentem. **PRZYPUSZCZENIE** = wniosek, wyliczenie ręczne lub coś, czego nie dało się sprawdzić.

## 1. rezerwo-app

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:13-44` | `RoomsController.List` | Jedyne miejsce, w którym nowa reguła i nowe pole trafiają do `GET /rooms`. Dziś brak `TimeProvider`, a `RoomRow` (ok. wiersze 78-86) nie ma strefy biura; zapytanie SQL nie łączy `offices`. Trzeba dołączyć `offices.time_zone` i wstrzyknąć `TimeProvider`. Filtr `officeId` jest w SQL, filtr `equipment` w pamięci (`OrdinalIgnoreCase`). Oba mają działać po zmianie. |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:19-43` | `List` (`await using var c`, `rows.Select(...)`) | Pułapka implementacyjna: połączenie jest zamykane na końcu metody, a `Select` jest leniwy. Dodatkowe zapytania do bazy wewnątrz `Select` mogłyby się wykonać po zamknięciu połączenia. Licznik trzeba policzyć przed `return` (zbuforować wynik). |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Dodanie pola zmienia konstruktor rekordu. Jedyne `new Room(` w `api/src` jest w `RoomsController.cs:35-43`. Serializacja używa domyślnych opcji (`Program.cs`, `AddControllers()` bez opcji JSON), więc nazwa pola w JSON zależy od istniejącej konwencji, jak `office_id` (patrz przypuszczenia). |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:46-75` | `RoomsController.Availability` | Używa `FinanceWeek.LocalDay` i `FinanceWeek.FollowingMidnightUtc` do wyznaczenia jednej doby. Plan zabrania zmian tej trasy. Brak zmiany w kodzie aplikacji, więc brak skutku, dopóki DLL pozostaje bez zmian. |
| `rezerwo-app/api/src/Rezerwo.Api/Rezerwo.Api.csproj:8-10`, `RoomsController.cs:6` | `Rezerwo.Finance.Weeks` (`FinanceWeek`) | DLL `api/lib/Rezerwo.Finance.Weeks.dll` jest jedynym źródłem `FinanceWeek`. Poza `RoomsController.cs` nie znaleziono jego użycia w żadnym z trzech repozytoriów. |
| `rezerwo-app/api/src/Rezerwo.Api/Program.cs:10`, `:30-35` | `TimeProvider.System`, `SeedAsync` | `TimeProvider` jest już zarejestrowany w DI, więc wstrzyknięcie do kontrolera nie wymaga nowej rejestracji. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/ApiFactory.cs:11-28` | `ApiFactory`, `Clock` | Osobna baza SQLite na instancję. Domyślny `FakeTimeProvider` ma `2026-12-01T09:00:00Z` (wtorek). Fabryka podmienia `TimeProvider` na `Clock`, więc testy REZ-101 mogą użyć `Clock.AdjustTime`. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/SqliteExtensions.cs:13`, `:122-148`; `Program.cs:30-35` | seed nadchodzących rezerwacji | Seed liczy daty względem `time.GetUtcNow()` w chwili zbudowania hosta (nie `ApiFactory`). Kolejność `Clock.AdjustTime` względem pierwszego `CreateClient()` decyduje, czy seed przesunie się razem z zegarem. Nie jest to wymuszone w kodzie. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:11-43` | testy `GET /rooms` | Sprawdzają status 200 i nazwę sali (`Tejo`) po filtrze `officeId=2`, nie kształt obiektu. Dodanie pola ich nie łamie. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/SqliteExtensions.cs:19-22`, `:39-50` | seed biur i sal | Seed zawiera oba biura (`Europe/Warsaw`, `Europe/Lisbon`) i sale 1-9. Sala 6 jest nieaktywna i nie pojawi się w `GET /rooms`. |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `OccupancyWindow.ForOffice` | Twardy poniedziałek 00:00 (`(7 + DayOfWeek - Monday) % 7`). Wywoływany tylko z testu `OccupancyWindowTests.cs:9-17`. Bez skutku dla `/rooms`, o ile nie zostanie ponownie użyty. Jeśli ktoś go użyje w REZ-101, odziedziczy północ zamiast 06:00. |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:9-17` | `Office_local_midnight_rotates_the_bucket` | Asercje na granicy północy w Warszawie. Pęknie tylko wtedy, gdy ktoś zmieni `OccupancyWindow`. |
| `rezerwo-app/api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-11` | `OccupancyCacheKey.ForOffice`, `Epoch` | Epoka `2025-01-06` (poniedziałek), kroki po 7 dni. Brak wywołań w repo. Dziś bez skutku. |
| `rezerwo-app/api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `BookingExportKey.Build` | Klucz oparty na tygodniu ISO. Brak wywołań w repo. Dziś bez skutku. |
| `rezerwo-app/api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `NextWeeklyOccurrence` | `AddDays(7)`. Bez skutku. |
| `rezerwo-app/api/src/Rezerwo.Api/Billing/BillingService.cs` | `FindCenters`, `LoadBookings` | Rozliczenie miesięczne. Bez skutku. |
| `rezerwo-app/web/packages/api-client/src/index.ts:1`, `:48`, `:51-52`, `:76` | `Room`, `ApiRoom`, `mapRoom`, `getRooms` | `mapRoom` wybiera pola jawnie, więc dodatkowe pole z API zostanie zignorowane. Interfejs i kompilacja bez zmian. |
| `rezerwo-app/web/packages/api-client/src/index.test.ts:13-21` | test mapowania | `toEqual` na zmapowanym obiekcie bez nowego pola, nie pęknie. |
| `rezerwo-app/web/apps/admin/components/AdminPage.tsx`, `web/apps/booking/components/BookingPage.tsx` | konsumenci `getRooms()` | Nie wyświetlają liczby rezerwacji. Bez skutku. |
| `rezerwo-app/web/apps/admin/components/occupancy-caption.ts:7-12` | `occupancyCaption` | Twardy poniedziałek. Brak wywołań w `web/`, czyli kod martwy w tym checkoucie. |
| `rezerwo-app/web/packages/date-utils/src/index.ts:12-14` | `toOfficeDate` | Data kalendarzowa biura, nie granica tygodnia. Bez skutku. |
| `rezerwo-app/context/foundation/zlote-reguly.md` | reguły 8 i 10 | Nie ma w nim definicji tygodnia. Reguła 8 (rozliczenie miesięczne) nie koliduje. |

### Przypuszczenia

1. Sygnatury `FinanceWeek.LocalDay` (zwraca `DateOnly`) i `Bounds` (zwraca lokalne `DateTime`, `Kind=Unspecified`) pochodzą z planu i `AGENTS.md`, nie z kodu DLL. Nie zostały zweryfikowane. Do sprawdzenia przez LSP po prośbie uczestnika.
2. Jeśli reguła tygodnia siedzi w DLL, to zmiana wersji DLL zmieniłaby też `Availability` bez zmiany kodu aplikacji.
3. Ostateczny kształt JSON (`weekly_booking_count` w snake_case) nie był uruchamiany. Wniosek wynika z braku opcji JSON w `Program.cs` i z istniejącego `office_id`.
4. Oczekiwane liczniki przy domyślnym zegarze (wyliczone z kodu seedu, nieuruchomione): tydzień Warszawy od `2026-11-30T05:00:00Z` do `2026-12-07T05:00:00Z`, Lizbony od `2026-11-30T06:00:00Z` do `2026-12-07T06:00:00Z`; sale 1-5 (Warszawa) po 4 rezerwacje, sale 7-9 (Lizbona) po 0. To pasuje do opisu seedu, ale wymaga uruchomienia testu.
5. Seed zapisuje `DateTime` UTC do SQLite jako tekst. Porównanie z granicami w zapytaniu musi używać tego samego formatu. Przekazanie napisu ISO z `T` i `Z` mogłoby rozjechać porównanie leksykograficzne. Nie sprawdzono, jak dokładnie `Microsoft.Data.Sqlite` zapisuje wartość.
6. `OccupancyCacheKey`, `BookingExportKey` i `occupancyCaption` mogą być wywoływane poza tym checkoutem. Brak wywołań w repo nie dowodzi, że są nieużywane.

## 2. rezerwo-e2e

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts:13-23` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Jedyny test, który zareaguje na nowe pole. Asercja `toEqual` na posortowanej liście dokładnie 7 kluczy (`capacity`, `equipment`, `hourly_rate_minor`, `id`, `is_active`, `name`, `office_id`). Po dodaniu `weekly_booking_count` test będzie padał na każdej sali. Uruchamia się tylko przy ustawionym `REZERWO_API_URL` (`playwright.config.ts`), więc przy domyślnym `npm test` jest pomijany. To skutek dodania pola, a nie początku tygodnia. To zamierzona zmiana kontraktu, więc aktualizacja testu nie jest ukrywaniem regresji, ale decyzja należy do zespołu. |
| `rezerwo-e2e/tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Jedyny helper wyznaczający początek tygodnia: poniedziałek wg dnia UTC, bez strefy i bez 06:00. Nie importowany przez żaden spec, więc dziś bez skutku. Użyty w teście nowej reguły dałby błędne wyniki dla poniedziałku 00:00-06:00. |
| `rezerwo-e2e/tests/fixtures/occupancy-response.ts:1-10` | `occupancyAt`, `occupancyResponse` | Zakodowana granica północy: rezerwacje `2026-12-13T22:59:59Z` i `2026-12-13T23:00:00Z` (poniedziałek 00:00 w Warszawie), pole `bookings_in_week: 1`. Nie importowany, więc dziś bez skutku. Po nowej regule obie rezerwacje należą do tygodnia 7-14 grudnia, więc oczekiwana wartość dla tego tygodnia zmieniłaby się z 1 na 2. |
| `rezerwo-e2e/tests/fixtures/admin-kpi.json:1-8` | `summaryGroups`, `nextGroupAt` | `nextGroupAt` = `2027-01-04T00:00:00+01:00` (poniedziałek 00:00). Wg nowej reguły byłoby 06:00. Nie importowany. |
| `rezerwo-e2e/tests/fixtures/finance-csv.ts:1-12` | `financeCsv` | Etykiety dat to poniedziałki (7 i 14 grudnia 2026). Etykiety się nie zmienią, ale przypisanie rezerwacji z poniedziałku 00:00-06:00 do kubełka tak. Nie importowany. |
| `rezerwo-e2e/tests/fixtures/dashboard-calendar.ts:1-5` | `dashboardCalendar` | `firstDayOfWeek: 1`, `endDateInclusive: true`. Początek w poniedziałek zgadza się z nową regułą, ale koniec włącznie jest sprzeczny z regułą (koniec wyłączny). Nie importowany. |
| `rezerwo-e2e/tests/fixtures/recurring-booking.ts:1-5` | `weeklySeries` | Środy co 7 dni. Bez zależności od granicy tygodnia. Nie importowany. |
| `rezerwo-e2e/tests/admin-rooms.spec.ts:3-27` | „pokazuje sale biura i przełącza miasta” | Asercje na nagłówki, liczbę wierszy i nazwy sal. Nowe pole nie pojawia się w tabeli. Padnie tylko, jeśli interfejs doda kolumnę (poza zakresem). |
| `rezerwo-e2e/tests/booking.spec.ts:3-26` | smoke i przepływ rezerwacji | Godziny 10:00-11:00, bez asercji o liczbie rezerwacji ani tygodniu. Bez skutku. |

### Nie znaleziono

- Innych testów wywołujących `/rooms` niż `api-rooms.spec.ts`.
- Snapshotów (`toMatchSnapshot`, `toHaveScreenshot`) i testów używających zegara lub strefy (`Date.now`, `page.clock`, `timezoneId`).
- Importów plików z `tests/fixtures/` i `tests/support/` w którymkolwiek specu (wg raportu subagenta).

### Przypuszczenia

1. Intencja fixture'ów (jaki tydzień mają reprezentować i czy mają służyć jako oczekiwane wartości) nie jest znana.
2. Admin-rooms i booking używają danych przykładowych (README e2e: „sample data”). Domyślna data w interfejsie rezerwacji nie była sprawdzana.

## 3. rezerwo-reports

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `rezerwo-reports/raport_tygodniowy.py:20-25` | `_week_bounds` | Główny punkt wpływu w repo. Poniedziałek 00:00 lokalnie (`time.min`), koniec wyłączny. Przy nowej regule start i koniec muszą być o 06:00. 06:00 nie wpada w przerwę zmiany czasu w Warszawie ani Lizbonie, więc `datetime.combine(..., tzinfo=zone)` da poprawny wynik. |
| `rezerwo-reports/raport_tygodniowy.py:59-64` | `rows_for_report` (`local_day = requested_day or now_utc.astimezone(zone).date()`) | Tydzień wyznaczany wyłącznie po dacie. Dla poniedziałku 00:00-06:00 lokalnie (bez `--tydzien`) zwróciłby nowy tydzień, a wg nowej reguły to jeszcze poprzedni. Wymaga porównania lokalnego `datetime` z granicą 06:00. Semantyka `--tydzien RRRR-MM-DD` („tydzień zawierający dzień”) wymaga decyzji, bo data nie wyraża godziny. |
| `rezerwo-reports/raport_tygodniowy.py:53`, `:61-65` | zapytanie `status = 'confirmed'`, strefa z `offices.time_zone`, `start <= booking < end` | Już zgodne z planem: tylko potwierdzone, po `starts_at_utc`, osobna strefa dla biura, koniec wyłączny. Bez zmian. |
| `rezerwo-reports/raport_tygodniowy.py:72-74` | `rows_as_json` | Eksportuje pole `bookings_in_week`. Nazwa nie zależy od początku tygodnia, ale jest sprzeczna z planem (patrz sprzeczności). |
| `rezerwo-reports/tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Asercja `== 2` dla poniedziałku 00:30 lokalnie (`2026-12-13T23:30Z`) zakłada nowy tydzień od północy. Po zmianie poprawna wartość to 1 (rezerwacja z 14.12 09:00Z i z 15.12 należą już do nowego tygodnia, a ta chwila jest jeszcze przed 06:00). Nazwa i komentarz też staną się nieprawdziwe. |
| `rezerwo-reports/tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | Asercje `== 1` zakładają, że rezerwacja z poniedziałku 00:00 jest poza tygodniem. Po zmianie obie rezerwacje (`...22:59:59Z` i `...23:00:00Z`) mieszczą się przed poniedziałkiem 06:00, więc wynik to 2 w obu blokach (7 grudnia i 23 marca). |
| `rezerwo-reports/tests/test_raport.py:36-40`, `:57-62`, `:78-98` | testy anulowanych, `starts` a `created_at`, pustych sal, JSON | Rezerwacje o 09:00Z są po 06:00 lokalnie, więc wyniki się nie zmieniają. |
| `rezerwo-reports/tests/test_raport.py:17` | fixture bazy | Wszystkie testy używają tylko biura Warszawa. Brak testu dla Lizbony. |
| `rezerwo-reports/definicje.md` (sekcje „Week”, „Bookings in a week”, wiersz o nazwie pola) | definicja metryki | Opisuje tydzień od poniedziałku 00:00 do końca niedzieli i nakazuje nazwę pola `bookings_in_week`. Stwierdza, że inne systemy mają dawać te same liczby. Po zmianie reguły definicja przestanie być prawdziwa. |
| `rezerwo-reports/README.md` (opis `--tydzien`) | opis działania | Zdanie, że bez `--tydzien` używana jest dzisiejsza data lokalna, będzie niepełne. |
| `rezerwo-reports/sql/manager_digest.sql:1-8` | CTE `cutoff` | Poniedziałek wyznaczany po dacie lokalnej, źródło `room_occupancy_day` (dzienna granulacja). Granicy 06:00 nie da się tu wyrazić bez zmiany granulacji. Brak wywołań w repo. |
| `rezerwo-reports/sql/room_history.sql:1-7` | `strftime('%Y-P%W', booking_day_local)` | Tydzień od północy, po dniu lokalnym. Rozjedzie się z nową definicją. Brak wywołań w repo. |
| `rezerwo-reports/sql/office_utilization.sql:1-9` | `date_trunc('week', ... AT TIME ZONE ...)` | Granica o północy. Składnia PostgreSQL, a `rezerwo-reports/AGENTS.md` mówi o SQLite. Brak wywołań i testów. |
| `rezerwo-reports/exports/finance_partition.py:4-9` | `_EPOCH`, `partition_key` | Epoka `2025-01-06`, 7-dniowe przedziały po dacie, bez strefy i godziny. Brak wywołań poza testem. |
| `rezerwo-reports/tests/test_export_contract.py:6-8` | `test_first_batch_after_holiday_rotates_partition` | Asercja na `2025-01-12` → `period=0000` i `2025-01-13` → `period=0001`. Pęknie tylko wtedy, gdy zmieni się `partition_key`. |
| `rezerwo-reports/sql/data_freshness.sql`, `exports/rolling_activity.py` | okno 7 dni | Okno kroczące, nie tydzień kalendarzowy. Bez skutku. |
| `rezerwo-reports/exports/` | — | Tylko dwa pliki `.py`. Brak zapisanych wyników zależnych od granicy tygodnia. |

### Nie znaleziono

- Odwołań do API `/rooms` ani pola `weekly_booking_count`. Raport czyta SQLite bezpośrednio, a `AGENTS.md` zabrania zależności od aplikacji.

### Przypuszczenia

1. Dzienna granulacja `room_occupancy_day` wynika z nazwy kolumny `booking_day_local`. Schematu tabeli nie ma w repo.
2. Wyniki testów „po zmianie” są wyliczone ręcznie z treści testów, nie uruchomione.
3. Czy pliki SQL (zwłaszcza `office_utilization.sql`) i `partition_key` są używane poza tym checkoutem, nie wiadomo. Subagent nie zdołał sprawdzić `.gitignore` ani odwołań do `exports/` (polecenie odrzucone).

## 4. Sprzeczności między źródłami (ustalone)

1. **Nazwa pola.** Plan i `REZ-101-changes.md` używają `weekly_booking_count`. `rezerwo-reports/definicje.md` oraz `raport_tygodniowy.py` używają `bookings_in_week`, tak samo fixture `occupancy-response.ts`. Decyzja do podjęcia przed implementacją.
2. **Koniec zakresu.** Plan: koniec wyłączny. `dashboardCalendar.endDateInclusive: true` zakłada włącznie (fixture nieużywany).
3. **Definicja tygodnia.** `definicje.md` mówi „poniedziałek 00:00”, plan „poniedziałek 06:00”. Po zmianie definicja, raport i API dadzą różne liczby, dopóki nie zostaną ujednolicone. Zakres REZ-101 obejmuje tylko API, więc rozbieżność jest do świadomej decyzji.
4. **Tygodnie ISO i `%W`.** `BookingExportKey` i `room_history.sql` zakładają tydzień od poniedziałku 00:00. Nowa reguła je rozjeżdża, jeśli zostaną użyte.

## 5. Podsumowanie

- **Zmiana w kodzie (zakres planu):** `RoomsController.List`, `Room` i nowy `WeeklyRoomCountTests.cs`.
- **Pęknie przez nowe pole, niezależnie od reguły:** `rezerwo-e2e/tests/api-rooms.spec.ts` (tylko z `REZERWO_API_URL`).
- **Zależy bezpośrednio od początku tygodnia i rozjedzie się z nową regułą (poza zakresem planu):** `_week_bounds` i `rows_for_report` w raporcie, dwa testy `test_raport.py`, `definicje.md`, `README.md` reports, `OccupancyWindow` z testem, `occupancyCaption`, `ledgerBucket`, fixture'y e2e.
- **Zależy pośrednio (tydzień ISO, `%W`, epoka poniedziałkowa), bez wywołań w repo:** `BookingExportKey`, `OccupancyCacheKey`, `finance_partition.py` z testem, trzy pliki SQL.
- **Bez skutku:** `Availability` (o ile DLL bez zmian), `RecurrenceSlot`, `BillingService`, okna kroczące 7 dni, klient `web`.
- **Do rozstrzygnięcia przed implementacją:** nazwa pola, zachowanie `FinanceWeek.LocalDay` i `Bounds` w DLL, kolejność `Clock.AdjustTime` względem budowy hosta w testach, aktualizacja `api-rooms.spec.ts`.
