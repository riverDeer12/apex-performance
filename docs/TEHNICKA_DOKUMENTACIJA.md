# Apex Performance API – tehnička dokumentacija

Tehnička dokumentacija backenda aplikacije Apex Performance (fitness coaching): ASP.NET 8 API,
repozitorij `apex-performance`. Sve u ovom dokumentu je napisano na temelju koda
(`src/ApexPerformance.API`, `tests/`, `.github/workflows`). Identifikatori, putanje i rute su
navedeni točno kako su u kodu.

> Stanje: prosinac 2026. Dokument ne sadrži tajne (ključeve, lozinke, connection stringove) – one
> postoje samo na serveru.

## Sadržaj

1. [Pregled](#1-pregled)
2. [Arhitektura](#2-arhitektura)
3. [Podatkovni model](#3-podatkovni-model)
4. [Moduli (Features)](#4-moduli-features)
5. [Pozadinski poslovi (Hangfire)](#5-pozadinski-poslovi-hangfire)
6. [Obavijesti i e-mail](#6-obavijesti-i-e-mail)
7. [Integracije](#7-integracije)
8. [Konfiguracija](#8-konfiguracija)
9. [Deploy](#9-deploy)
10. [Testovi](#10-testovi)
11. [Postojeća API dokumentacija](#11-postojeća-api-dokumentacija)
12. [Poznata ograničenja i nalazi](#12-poznata-ograničenja-i-nalazi)

---

## 1. Pregled

### 1.1 Namjena

API je backend za:

- **web aplikaciju** (Angular, repozitorij `apex-performance-web`) za administratore, trenere i
  klijente – API je i poslužuje iz svog `wwwroot` foldera,
- **mobilne aplikacije** (iOS i Android) za trenere i klijente (push obavijesti, Live Activity,
  Apple Health / Health Connect),
- **webshop** na `shop.apex-performance.fit` (zaseban statički Angular, koristi `api/shop/*`),
- stariji webshop / cjenik brenda **ReViv Plus** (Stripe plaćanja, BoxNow dostava, dnevni cjenik).

Glavne domene: korisnici, uloge i dozvole; klijenti i treneri; termini (appointments), zahtjevi za
termine, ponavljajući termini i vremenski slotovi; krediti (paketi treninga); treninzi, predlošci
treninga, vježbe i osobni rekordi; mjerenja tijela, FMS, ciljevi i mjesečni osvrti; chat
trener ↔ klijent; push obavijesti; webshop.

Okruženja:

| Okruženje | Web + API | `ASPNETCORE_ENVIRONMENT` |
|---|---|---|
| Produkcija | `https://apex-performance.fit` (API pod `/api`) | `Production` |
| Test | `https://test.apex-performance.fit` (API pod `/api`) | `Test` |

### 1.2 Tehnološki stog

Iz `src/ApexPerformance.API/ApexPerformance.API.csproj` (`TargetFramework` `net8.0`, `Nullable` i
`ImplicitUsings` uključeni, `InvariantGlobalization` `false`):

| Paket | Verzija | Namjena |
|---|---|---|
| FastEndpoints / FastEndpoints.Security | 5.32.0 | Endpointi (REPR), JWT izdavanje i provjera |
| Microsoft.EntityFrameworkCore (+ .SqlServer, .Design) | 8.0.0 | ORM, SQL Server, migracije |
| EFCore.BulkExtensions | 8.0.0 | Bulk operacije |
| Hangfire, Hangfire.AspNetCore, Hangfire.SqlServer | 1.8.21 | Pozadinski i ponavljajući poslovi |
| FirebaseAdmin | 3.5.0 | FCM push obavijesti, Live Activity push |
| Stripe.net | 48.5.0 | Plaćanja (Checkout), webhookovi |
| MailKit | 4.12.0 | Slanje e-maila (SMTP) |
| Serilog, Serilog.AspNetCore | 4.2.0 / 9.0.0 | Logiranje |
| ClosedXML | 0.105.0 | Excel (uvoz vježbi) |
| libphonenumber-csharp | 9.0.21 | Validacija telefonskih brojeva |
| Swashbuckle.AspNetCore | 6.4.0 | Swagger / OpenAPI |
| Microsoft.AspNetCore.OpenApi | 8.0.0 | OpenAPI metapodaci |
| JetBrains.Annotations | 2024.3.0 | Anotacije |
| xunit.extensibility.core | 2.9.2 | (referenciran u API projektu) |

SignalR (chat) je dio ASP.NET Corea. Baza je **Microsoft SQL Server** (jedna baza po okruženju;
Hangfire koristi istu bazu, shema `hangfire`). Hosting: **IIS** na Windows serveru (vidi
[Deploy](#9-deploy)).

### 1.3 Struktura rješenja

`ApexPerformance.sln` sadrži dva projekta:

| Projekt | Putanja | Opis |
|---|---|---|
| `ApexPerformance.API` | `src/ApexPerformance.API` | Web API (net8.0) |
| `ApexPerformance.Tests` | `tests/ApexPerformance.Tests` | xUnit testovi (net8.0) |

Struktura `src/ApexPerformance.API`:

| Folder / datoteka | Sadržaj |
|---|---|
| `Program.cs` | Registracija servisa, pipeline, raspored Hangfire poslova |
| `Extensions/` | `RateLimiting`, `UserSessionTokenValidation`, `HangfireDashboardAuthPolicy` (`HangfireDasboardAuthPolicy.cs`), prazna `ServiceExtensions` |
| `Middlewares/` | `CancelledRequests`, `AdditionalRequestLogging` |
| `Database/` | `ApexPerformanceContext`, `ApexPerformanceContextFactory` (design-time), `AuditTrail`, `Entities/`, `Configurations/` (Fluent API po entitetu), `Migrations/`, `Seeding.sql` |
| `Features/` | FastEndpoints endpointi po domenama (237 endpointa) |
| `Services/` | `Interfaces/` + `Implementation/` poslovnih servisa |
| `BackgroundJobs/` | Hangfire poslovi |
| `Hubs/` | `ChatHub` (SignalR) i `SubClaimUserIdProvider` |
| `Templates/` | HTML predlošci e-mailova |
| `Utilities/` | Čista poslovna pravila bez baze (testirana), BoxNow DTO-i, Google Translate konektor, Excel |
| `Constants/` | Uloge, dozvole, kodovi grešaka, statusi, tipovi push obavijesti, tekstovi… |
| `Shared/` | DTO-i, ekstenzije datuma, validacije plaćanja |
| `wwwroot/` | Build Angular web aplikacije (u gitu je samo `index.html`; na serveru se ne prepisuje deployem) |

Ostalo u korijenu repozitorija: `ApexPerformanceCollection/` (Bruno `.bru` kolekcija zahtjeva po
domenama) i `docs/` (API dokumentacija za klijentske aplikacije). Deploy rade GitHub Actions
workflowi u `.github/workflows/`.

Bruno kolekcija ne sadrži prijavne podatke: `apiToken`, `loginUsername`, `loginPassword`, `boxNowClientId`,
`boxNowClientSecret` i `boxNowToken` su tajne varijable okruženja (`vars:secret`). Vrijednosti se upisuju u Brunu
pod Environments i ostaju samo na računalu; u `.bru` datoteke se ne upisuju.

---

## 2. Arhitektura

### 2.1 Registracija servisa (`Program.cs`)

- `AddAuthenticationJwtBearer` (FastEndpoints.Security) s ključem iz `JWTSecretKey`, uz dva
  `JwtBearerEvents`:
  - `OnMessageReceived` – za putanju chat huba (`ChatHub.Path` = `/api/hubs/chat`) token se čita iz
    query parametra `access_token` (preglednici ne mogu slati zaglavlja na WebSocket).
  - `OnTokenValidated` = `UserSessionTokenValidation.ValidateAsync` (vidi 2.3).
- `AddAuthorization()`, `AddFastEndpoints()`.
- `AddDbContext<ApexPerformanceContext>` sa SQL Serverom (`ConnectionStrings:DefaultConnection`);
  `RelationalEventId.ConnectionError` se logira kao upozorenje (klijent koji odustane dok se veza
  otvara ne smije okinuti alert e-mail).
- Scoped poslovni servisi: `IAppointmentService`, `IAuthenticationService`, `IClientService`,
  `ICoachService`, `ICurrentUserService`, `IIngredientService`, `IEmailService`, `IRecipeService`,
  `IRecurringAppointmentService`, `ITimeSlotService`, `IUserService`, `IPersonalRecordService`,
  `IPriceListService`, `ShopSettings`, `ShopOrderService`, `TrainingPriceListService`, `ShopPaymentEvents`.
- Singletoni: `IChatEncryptionService`, `IFcmService`, `INotificationService`,
  `IUserIdProvider` → `SubClaimUserIdProvider`, Stripe `ProductService` / `PriceService`.
- `AddSignalR()`, `AddApiRateLimiting()`.
- Hangfire s SQL Server storageom (shema `hangfire`, `QueuePollInterval` 15 s,
  `SlidingInvisibilityTimeout` 5 min), server s `WorkerCount = max(broj CPU-a, 2)` i redovima
  `default`, `critical`.
- `FirebaseApp.Create` s vjerodajnicom iz datoteke na putanji `Firebase:CredentialsPath`.
- Serilog se konfigurira iz konfiguracije (`ReadFrom.Configuration`).

### 2.2 Request pipeline

Redoslijed middlewarea kako je u `Program.cs`:

| # | Middleware | Napomena |
|---|---|---|
| 1 | `UseCors` | `AllowAnyOrigin`, `AllowAnyMethod`, `AllowAnyHeader` |
| 2 | `UseRateLimiter` | Politike iz `Extensions/RateLimiting.cs` |
| 3 | `CancelledRequests` | Zahtjev koji je klijent prekinuo logira se kao informacija i dobiva status `499`, ne kao greška |
| 4 | `UseFastEndpoints` | Svi endpointi iz `Features/` |
| 5 | `UseAuthentication`, `UseAuthorization` | |
| 6 | `MapHub<ChatHub>("/api/hubs/chat")` | SignalR chat |
| 7 | `UseDeveloperExceptionPage`, `UseSwagger`, `UseSwaggerUI` | **Samo** u `Development` i `Test` okruženju |
| 8 | `UseStaticFiles` + `MapFallbackToFile("index.html")` | Angular SPA iz `wwwroot` (vidi 2.7) |
| 9 | `UseSerilogRequestLogging` | Prekinuti zahtjevi → `Warning`; iznimka ili status > 499 → `Error`; inače `Information` |
| 10 | `AdditionalRequestLogging` | Logira korisnika i tijelo ne-GET zahtjeva (JSON/tekst), polja čije ime sadrži `password`, `token` ili `secret` zamjenjuje s `***`, tijelo skraćuje na 4000 znakova |
| 11 | `UseHttpsRedirection` | |
| 12 | `UseHangfireDashboard("/jobs")` | Autorizacija: `HangfireDashboardAuthPolicy` |

Nakon builda `Program.cs` registrira ponavljajuće poslove i jednokratno (pri svakom startu) stavlja u
red: `AppointmentReminderJob.ScheduleUpcoming`, `IPersonalRecordService.CalculateMissingRecordsAsync`
i `WorkoutMusclesJob.FillMissingAsync` (vidi [poglavlje 5](#5-pozadinski-poslovi-hangfire)).

### 2.3 Autentikacija (JWT i korisničke sesije)

- **Prijava**: `POST api/authentication/login` (`LoginRequest(Username, Password, RememberMe, Profile?)`) vraća
  `LoginResponse(Token, Profile, Profiles)`. Token traje **1 dan**, odnosno **30 dana** uz `RememberMe`
  (`AuthenticationService.GetTokenExpiration`).
- **Prijava trenera kao klijenta** (`Features/Authentication/LoginProfiles.cs`): korisnik s ulogom `Coach`
  bira profil `Coach` ili `Client` (`Profiles` = `["Coach","Client"]`); ostali nemaju izbor (`Profiles` prazan,
  `Profile` = `null`; poslani `Client` se zanemaruje, `Coach` vraća `1101`). Trener bez `Profile` (starije
  aplikacije) prijavljen je kao trener. Aplikacije nakon prijave pokažu izbor kad je `Profiles` duži od 1 i, ako
  korisnik odabere drugi profil, ponove prijavu s njim (nova sesija zamjenjuje prethodnu).
  Kao `Client` token ima samo ulogu `Client` i njene dozvole (`GenerateJwtToken(..., roles)`), pa vrijede sva
  pravila za klijente, a nijedno pravo osoblja. Pri prvoj takvoj prijavi nastaje trenerov **vlastiti klijentski
  profil**: `Client` na istom korisničkom računu (podaci iz `Coach`, 0 kredita; obrisan se vraća) i `CoachClient`
  veza na tog trenera. Zato u profilu trenera sebi planira i završava treninge kao svakom svom klijentu, a u
  profilu klijenta vidi svoje treninge i šalje treninge s drugih uređaja (`api/external-activities`) kao klijent.
  Vide ga samo on i administratori (ostali treneri vide samo svoje klijente). `api/profile` kao `Client` vraća
  `ProfileType = Client`, samo ulogu `Client` i `IsCoachInClientProfile = true` (aplikacije tada prikazuju
  kalendar treninga i uvoz vlastitih treninga), inače trener s vlastitim klijentskim profilom ostaje `Coach`.
  Bez migracije: profil se prepoznaje po istom `UserId` na `Coach` i `Client`.
- Token sadrži uloge (`role`), dozvole (`permissions`), `sub` (id korisnika) i `session_id`
  (`UserSessionSettings.SessionIdClaim`).
- **Kolačić za web** (`Extensions/SessionCookie.cs`): prijava uz body postavlja i kolačić
  `__Host-apex_session` s istim tokenom (HttpOnly, Secure, SameSite=Strict, Path=/, bez Domain,
  istječe s tokenom). Web se prijavljuje kolačićem, aplikacije i webshop i dalje šalju Bearer header.
  Redoslijed tokena: `Authorization` header uvijek ima prednost, zatim `access_token` na chat hubu,
  zatim kolačić. Kolačić vrijedi samo na zahtjevima s istog origina (`Sec-Fetch-Site: same-origin`,
  a bez tog zaglavlja `Origin` mora biti `https://` + ovaj host), jer SameSite poddomene poput
  `test.apex-performance.fit` smatra istim siteom. CORS ostaje bez `AllowCredentials`. Pravila za
  linkove lozinke vrijede i za token iz kolačića. Odjava briše kolačić, i kad sesija više ne vrijedi.
- **Jedna sesija po korisniku**: prijava opoziva sve ostale aktivne sesije korisnika
  (`RevokeReason` = `NewLogin`). Webshop ima svoje sesije (`UserSession.Channel` = `Shop`) koje
  prijava u aplikaciju ne gasi i obrnuto.
- **Nova lozinka odjavljuje ostale prijave** (`Extensions/UserSessionRevocation.cs`): `reset-password`
  u istom spremanju opoziva sve druge aktivne sesije korisnika, i webshop (`RevokeReason` =
  `PasswordChanged`). Sesija iz koje je lozinka promijenjena ostaje; postavljanje iz linka iz maila
  nema sesiju pa gasi sve.
- **Obrisani računi** (`UserAccountAccess.IsClosed`): ne može se prijaviti (aplikacije, web, webshop) obrisan
  korisnik, obrisan trener (ni kad ima vlastiti klijentski profil) ni obrisan klijent koji nije trener. Prijava
  vraća isto što i za nepostojećeg korisnika (`1202`, webshop `1102`), „zaboravljena lozinka” ne šalje mail, a
  linkovi za lozinku ne vrijede. Provjera se radi i na svakom zahtjevu s tokenom, pa postojeće sesije prestaju
  vrijediti odmah; brisanje ih uz to opoziva (`RevokeReason` = `Administrator`). Aktivan administratorski profil i
  uloga SuperAdmin zadržavaju prijavu. Vraćanje (`IsDeleted = false`) ponovno otvara račun, ali za to nema endpointa.
  Superadmin ne može obrisati vlastiti račun (`1101`).
- **Provjera tokena pri svakom zahtjevu** (`UserSessionTokenValidation`):
  - token s ulogama (prijava) – mora postojati `UserSession` s tim `session_id`, istim korisnikom,
    `RevokedAt == null` i `ExpiresAt > now`; inače `401`,
  - token za link lozinke (claim `purpose=set-password`) – vrijedi **samo** na
    `POST api/users/reset-password` i samo dok se lozinka korisnika nije promijenila; drugdje `401`,
  - token s bilo kojom drugom namjenom – odbijen svugdje,
  - token bez uloga i bez namjene (linkovi poslani prije uvođenja namjene, prosinac 2026.) – samo na
    `POST api/users/reset-password`, dok ne istekne (najviše 72 h); drugdje `401`.
- **Linkovi za lozinku** (`Extensions/PasswordLinkTokens.cs`): novi klijent/trener (72 h,
  `AuthenticationService.GenerateSetPasswordToken`), registracija (`RegisterUser`, 10 min) i
  zaboravljena lozinka (`ForgotPassword`, 10 min). Token nema uloga ni dozvola; ima `sub`,
  `purpose=set-password` i `pwd_stamp` – HMAC (ključ izveden iz `JWTSecretKey`) trenutnog hasha
  lozinke. Kad se lozinka postavi, žig više ne odgovara i link prestaje vrijediti (jednokratan).
  Isti endpoint koriste i prijavljeni korisnici za promjenu lozinke (web, iOS, Android) s običnim
  tokenom.
- Token za Hangfire dashboard potpisan je izvedenim ključem i ne prolazi provjeru API-ja.
- Odjava (`POST api/authentication/logout`) i opoziv od strane super admina
  (`POST api/user-sessions/{sessionId}/revoke`) postavljaju `RevokedAt` (`Logout` / `Administrator`).
- Lozinke se spremaju kao hash (`User.HashPassword`): ASP.NET Core `PasswordHasher<User>` (PBKDF2,
  HMAC-SHA512, 100 000 iteracija, slučajna sol; 84 znaka u stupcu od 200). Stari hashevi (SHA-512
  bez soli, 128 hex znakova, do prosinca 2026.) i dalje vrijede: `User.IsValidPassword` ih prepozna,
  a nakon uspješne prijave (`Login`, `ShopLogin`) lozinku ponovno hashira novim algoritmom i sprema
  uz sesiju. Time se mijenja i žig lozinke, pa linkovi za lozinku poslani prije te prijave više ne
  vrijede (korisnik zna lozinku).
- Nova lozinka (`CreateUser`, `reset-password` – postavljanje iz linka i promjena lozinke) mora
  imati barem 8 znakova (`AuthenticationSettings.MinPasswordLength`), inače validacijski kod
  `1003` (PasswordTooShort). Prijava i dalje prima i kraće stare lozinke.
- Linkovi za postavljanje lozinke novim klijentima/trenerima vrijede 72 h
  (`AuthenticationSettings.SetPasswordLinkValidHours`).

### 2.4 Uloge i dozvole

Uloge (`Constants/UserRoles.cs`): `SuperAdmin`, `Administrator`, `Coach`, `Client`.

Endpoint ograničava pristup na jedan od načina:

| Način | U kodu | Značenje |
|---|---|---|
| Uloga | `Roles(UserRoles.X, …)` | Korisnik mora imati jednu od navedenih uloga |
| Dozvola | `Permissions(UserPermissions.X)` | Token mora sadržavati dozvolu |
| Anonimno | `AllowAnonymous()` | Bez prijave |
| (ništa) | – | Bilo koji prijavljeni korisnik; dodatna pravila (npr. "trener vidi samo svoje klijente") provjerava handler |

Dozvole (`Constants/UserPermissions.cs`) su grupirane po domeni: `Appointments`
(`CanGetAppointments`, `CanCreateAppointment`, `CanUpdateAppointment`, `CanDeleteAppointment`,
`CanApproveAppointment`, `CanDeclineAppointment`, `CanProgressAppointment`, `CanCancelAppointment`),
`BodyMeasurements`, `Clients`, `Coaches`, `FunctionalMovementScreens` i `RecurringAppointments`
(svaka s `CanGet…`, `CanCreate…`, `CanUpdate…`, `CanDelete…`).

Koje dozvole ulaze u token (`AuthenticationService.GetUserPermissions`):

- `SuperAdmin` – sve dozvole iz tablice `Permissions`,
- `Administrator` – sve osim kategorija `Users`, `UserRoles` i `Administrators`,
- ostali – dozvole dodijeljene njihovim ulogama preko `RolePermissions` (uređuje super admin kroz
  `api/permissions/*` i `api/roles/*`).

### 2.5 Rate limiting

`Extensions/RateLimiting.cs` – fiksni prozori **po IP adresi** (`Connection.RemoteIpAddress`;
forwarded zaglavlja se ne koriste), bez reda čekanja. Endpoint uključuje politiku s
`RequireRateLimiting(RateLimiting.X)`.

| Politika | Ograničenje | Koristi |
|---|---|---|
| `registration` | 5 / 1 h | `POST api/users/register` |
| `login` | 30 / 5 min | `POST api/authentication/login`, `POST api/shop/login` |
| `password-reset` | 5 / 15 min | `POST api/authentication/forgot-password` |
| `chat-messages` | 120 / 1 min | slanje poruka i slika u chatu |
| `chat-reports` | 10 / 1 h | prijava razgovora |
| `shop-checkout` | 20 / 10 min | `POST api/shop/checkout` |
| `shop-promo-check` | 20 / 10 min | provjera promo koda, obavijest o zalihi |
| `shop-visits` | 60 / 1 min | `POST api/shop/visits` |
| `shop-contact` | 5 / 1 h | `POST api/shop/contact` |
| `inquiries` | 5 / 1 h | `POST api/inquiries` |

Dodatno, **globalni limiter** za `/api/users/register`: najviše 50 registracija na sat ukupno (zaštita
od botneta). Odbijeni zahtjev dobiva `429`, zaglavlje `Retry-After` i tijelo u istom obliku kao ostale
greške: `{ statusCode: 429, message, errors: { generalErrors: ["1500"] } }`.

### 2.6 FastEndpoints konvencije

- Jedan endpoint = jedna klasa (`Endpoint<TRequest, TResponse>` ili `EndpointWithoutRequest<T>`),
  najčešće jedna datoteka po endpointu u `Features/<Domena>/`; noviji moduli (Shop, Notifications,
  Rules, Chat slike, PriceLists) drže više endpointa u jednoj datoteci.
- Request i response su `record` tipovi u istoj datoteci (npr. `CreateBodyMeasurementRequest`,
  `CreateBodyMeasurementResponse`).
- Ruta i pristup se definiraju u `Configure()`: `Post("api/…")`, `Roles(…)` / `Permissions(…)` /
  `AllowAnonymous()`, `Options(x => x.WithTags("…"))` (Swagger tag), po potrebi
  `RequireRateLimiting(…)` i `AllowFileUploads()`.
- Validacija: `Validator<TRequest>` (FluentValidation) u istoj datoteci, npr.
  `CreateBodyMeasurementValidator`; poruke su kodovi iz `ErrorCodes`.
- Greške: `ThrowError(ErrorCodes.X)` – klijent dobiva `400` s kodom. Kodovi
  (`Constants/ErrorCodes.cs`):

| Raspon | Kodovi |
|---|---|
| 1000–1099 validacija | `1000` Required, `1001` NotValid, `1002` DuplicatesNotAllowed, `1003` PasswordTooShort (nova lozinka kraća od 8 znakova) |
| 1100–1199 auth | `1100` NotAuthorized, `1101` UnauthorizedAction, `1102` WrongUserNameOrPassword, `1103` NotApproved, `1104` RolesNotProvided |
| 1200–1299 nije pronađeno / stanje | `1200` NotFound, `1201` AlreadyChanged, `1202` UserNotFound |
| 1300–1399 konflikt | `1300` AlreadyExists, `1301` UsernameAlreadyExists, `1302` EmailAlreadyExists, `1303` OutOfStock, `1304` PromoCodeInvalid, `1305` PromoCodeNotApplicable, `1306` NotEnoughCredits |
| 1400–1499 sustav | `1400` SavingError, `1401` ErrorSendingEmail |
| 1500–1599 limiti | `1500` TooManyRequests |

- Sporedni posao (e-mail, push) se iz endpointa šalje u Hangfire
  (`BackgroundJob.Enqueue(...)`), tako da zahtjev ne čeka.
- Pravila bez baze su izdvojena u `Utilities/` ili `*Rules`/`*Access` klase da bi bila unit
  testirana (npr. `ClientPackage`, `TrainingSessions`, `ExternalActivityRules`).
- Swagger UI je dostupan samo u `Development` i `Test` (test health check deploya koristi
  `/swagger/v1/swagger.json`).

### 2.7 Posluživanje Angular web aplikacije

API poslužuje build Angular aplikacije iz `wwwroot`:

- `UseStaticFiles` s `Cache-Control` po vrsti datoteke:
  - `index.html` → `no-cache, no-store, must-revalidate`,
  - datoteke pod `/assets/` i `/media/` → `public, max-age=3600, must-revalidate` (imena se ne
    mijenjaju između buildova),
  - ostale (hashirani `main-*.js`, `chunk-*.js`, `styles-*.css`) → `public, max-age=31536000, immutable`.
- `MapFallbackToFile("index.html")` – sve rute koje nisu API ni statička datoteka vraćaju
  `index.html` (Angular routing).
- U csproju je `wwwroot` isključen iz publisha, a deploy ga ne dira (`robocopy /XD wwwroot`): web
  aplikacija se objavljuje zasebno iz repozitorija `apex-performance-web`.

### 2.8 Ostalo

- **Audit log**: `ApexPerformanceContext.SaveChangesAsync` postavlja `CreatedAt/CreatedBy`,
  `UpdatedAt/UpdatedBy` za `BaseEntity` (id prijavljenog korisnika iz `ICurrentUserService`) i preko
  `AuditTrail` zapisuje promjene u `AuditLogs` (`Action`, `EntityType`, `EntityId`, `Changes`…).
  Neuspjeh pisanja audita ne ruši zahtjev.
- **Logovi**: Serilog JSON datoteke u folderu `Logs` aplikacije; čita ih `Features/Logs`
  (`LogFileReader`) i `ErrorAlertJob`.
- **Hangfire dashboard** (`/jobs`): pristup ima `SuperAdmin` ili nositelj posebnog tokena iz
  `GET api/background-jobs/dashboard-token` (`/jobs?token=…`, zatim kolačić `jobs_dashboard`,
  vrijedi 8 h). Token je potpisan ključem izvedenim iz `JWTSecretKey`, pa ne vrijedi za API.

---

## 3. Podatkovni model

### 3.1 Općenito

- `ApexPerformanceContext` (EF Core, SQL Server); konfiguracije se primjenjuju iz assemblyja
  (`ApplyConfigurationsFromAssembly`), po jedna klasa u `Database/Configurations/`.
- Većina entiteta nasljeđuje `BaseEntity`: `Id` (Guid), `CreatedAt`, `CreatedBy`, `UpdatedAt`,
  `UpdatedBy`, `IsDeleted`, `DeletedAt` i metodu `Delete()`.
- `UserType : BaseEntity` dodaje `UserId` / `User` – osnova za `Administrator`, `Coach`, `Client`.
- **Soft delete**: brisanje postavlja `IsDeleted = true` i `DeletedAt`. Globalni query filter
  `!IsDeleted` imaju: `Client`, `Training` (i preko njega `TrainingExercise`), `BodyMeasurement`,
  `FunctionalMovementScreen`, `MonthlyReview`, `Ingredient`, `DeviceToken` (i preko njega
  `LiveActivityToken`), `PriceListProduct`. Ostali entiteti s `IsDeleted` filtriraju se u upitima.
  `ShopProductVariant` ima svoj `IsDeleted` (uklonjene varijante ostaju zbog starih narudžbi).
- Šifrarnici (`Database/Entities/Catalog`): `AppointmentType`, `AppointmentStatus`,
  `AppointmentRequestType`, `AppointmentRequestStatus`, `PaymentType`, `PaymentStatus`, `TimeSlot`,
  `WorkoutType` (`Id`, `Name`, `Description`).
- Poslovni statusi (`BusinessStatuses`): `Approved`, `Declined`, `InProgress`, `Pending`, `Canceled`.

### 3.2 Korisnici, uloge, dozvole, sesije

| Entitet | Ključna polja | Veze |
|---|---|---|
| `User` | `UserName`, `Email`, `Password` (hash), `EmailConfirmed` | 1–N `UserRole`; 1–1 `Administrator` / `Coach` / `Client` |
| `Role` | `Name`, `Description` | N–N `User` (`UserRole`), N–N `Permission` (`RolePermission`) |
| `Permission` | `Name`, `Description`, `Category` | N–N `Role` |
| `UserSession` | `UserId`, `IpAddress`, `UserAgent`, `RememberMe`, `ExpiresAt`, `Channel` (`null` / `Shop`), `RevokedAt`, `RevokeReason` | N–1 `User` |
| `UserProfilePicture` | `UserId`, `ContentType`, slika u bazi, `UpdatedAt` | 1–1 `User` |
| `DeviceToken` | `Token` (FCM), `Platform`, `AppVersion`, `BuildNumber`, `OsVersion`, `DeviceModel`, `Language` | N–1 `User` |
| `LiveActivityToken` | `DeviceTokenId`, `Kind` (`PushToStart` / `Update`), `TrainingId`, `Token` | N–1 `DeviceToken` (cascade) |
| `UserNotification` | `UserId`, `Type`, `Title`, `Body`, `Data`, `CreatedAt`, `ReadAt` | popis obavijesti u aplikaciji |
| `AuditLog` | `Timestamp`, `UserId`, `Action`, `EntityType`, `EntityId`, `EntityName`, `Changes` | – |

### 3.3 Klijenti, treneri, administratori

| Entitet | Ključna polja | Veze |
|---|---|---|
| `Administrator` | `FirstName`, `LastName` | 1–1 `User` |
| `Coach` | `FirstName`, `LastName`, `Email`, `Phone` | N–N `Client` (`CoachClient`), N–N `Appointment` (`CoachAppointment`), N–N `TimeSlot` (`CoachTimeSlot`), 1–N `RecurringAppointment` |
| `Client` | `FirstName`, `LastName`, `Email`, `Phone`, `Credits`, `Plan` | N–N `Coach`, N–N `Appointment` (`ClientAppointment`), N–N `RecurringAppointment` (`ClientRecurringAppointment`), 1–N mjerenja, FMS… |
| `CoachClient` | `CoachId`, `ClientId` | veza trener–klijent (temelj pristupa i chata) |

`Client.Plan` (`ClientPlans`): `PrivateCoaching`, `OnlineCoaching`, `Membership`. O planu ovisi koje
vježbe klijent vidi (`WorkoutPlanAccess`: individualni treninzi – samo mobilnost i istezanje; online
coaching – sve; membership – nijedna) i traže li se pravila suradnje (`Rules`).

**Demo računi (recenzenti App Storea i Google Playa)**: demo račun je korisnik čije korisničko ime
sadrži „demo” (bez obzira na velika i mala slova, `DemoAccounts`, `Features/Clients/DemoAccounts.cs`).
Odvojeni su od stvarnog rada studija: trener i administrator ne vide demo klijente u popisima
(`GET api/clients`, `api/clients/coach/{id}`, `POST api/clients/coaches`) i ne mogu im spremati treninge,
mjerenja, termine ni ostalo što ide kroz `TrainingAccess.CanManageClient`; demo trener vidi i bira samo
demo klijente. Samo SuperAdmin vidi oboje (upravljanje računima). Demo klijent ide samo s demo trenerom:
`POST api/appointments`, `POST/PUT api/recurring-appointments` i `POST api/coaches/{id}/assign-clients`
odbijaju miješanje (`NotValid`). Postojeće dodjele i termini se ne mijenjaju, samo se skrivaju.

**Krediti (paket treninga)**: `Client.Credits` je broj preostalih treninga. Postavlja ga
administrator/trener kroz `PUT api/clients/{id}`; odobravanje termina skida 1 kredit po klijentu
(`ClientService.RemoveClientsCredits`). Od 29. 12. 2026. i trening koji osoblje spremi (`POST api/trainings`) skida
1 kredit klijentu s individualnim treninzima (`Features/Trainings/TrainingCredits.cs`, na zahtjev trenera: da ne mora
nakon upisa treninga ručno smanjivati kredite). Najviše jedan kredit po klijentu na dan (hrvatsko vrijeme): ništa ako
je klijent tog dana imao odobren ili pokrenut termin (kredit je skinut pri odobravanju) ili ako je drugi trening tog
dana već skinuo kredit; klijent bez kredita dobije spremljen trening bez skidanja (ishod `NoCredits`, nikad u minus);
online coaching, membership i trener kao klijent se ne diraju. Trening pamti `CreditTaken`, a brisanje
(`DELETE api/trainings/{id}`) vraća taj kredit. Odluka i skidanje su pod zaključavanjem klijenta (isto kao odobravanje
termina), u transakciji spremanja treninga. Uvoz treninga (`api/trainings/import`) i treninzi s drugih uređaja ne
skidaju kredit. Termin odobren tek nakon upisa treninga istog dana naplaćuje se zasebno (odobravanje ne gleda treninge),
kao ni izmjena datuma treninga ne mijenja kredite. Krediti nikad ne idu ispod nule: skidanje više kredita nego što klijent ima
ne mijenja ništa i vraća `1306` NotEnoughCredits (npr. odobravanje termina ili pridruživanje klijentu bez kredita).
Promjena se računa od stanja u bazi u trenutku promjene, pod zaključavanjem klijenta (vidi `AppointmentLock`), pa se
dvije istovremene promjene istog klijenta (preko dva termina, ili rasporeda i otkazivanja) ne pregaze. Ručno
postavljanje kredita (`PUT api/clients/{id}`) i dalje postavlja zadanu vrijednost bez zaključavanja. Pri 1 preostalom kreditu šalje se e-mail
`LowCreditsAlertEmail` (`ClientService.NotifyLowCredits`, nakon spremanja odnosno commita), pri 0 `NoCreditsEmail`, uz push `package_reminder` (`PackageReminderJob`).
`ClientPackage` računa "odrađeno ovaj mjesec" za početni ekran aplikacija.

**Zaključan klijent (potrošen paket)**: `ClientLock.IsLocked` – klijent s individualnim treninzima
(`PrivateCoaching`) koji nema kredita (`Credits <= 0`) ni odobrenog termina koji još nije završio.
`GET api/clients/current-client` to šalje kao `isLocked`; web i aplikacije tada zaključaju sve osim
profila, uz poruku da će ostalo biti dostupno nakon nadoplate kredita. Online coaching i membership ne
koriste kredite i nikad nisu zaključani, kao ni trener prijavljen kao klijent ni klijent koji još čeka
trenera (`hasCoach` false; aplikacije mu pokazuju da čeka trenera). API zasad ne odbija
pozive zaključanog klijenta (zaključavanje je u klijentskim aplikacijama, kao i pravila suradnje).

### 3.4 Termini, slotovi, zahtjevi, ponavljajući termini

| Entitet | Ključna polja | Veze |
|---|---|---|
| `TimeSlot` (šifrarnik) | `Day` (`DayOfWeek`), `StartTime`, `EndTime` | N–N `Coach` (`CoachTimeSlot`, s `IsActive`) |
| `Appointment` | `StartTime`, `EndTime`, `AppointmentTypeId`, `AppointmentStatusId`, `TimeSlotId`, `AppointmentLocationId?` | N–N `Client`, N–N `Coach` |
| `AppointmentLocation` | `Name`, `Address`, `Latitude`, `Longitude`, `GoogleMapsUrl` | 1–N `Appointment` |
| `AppointmentRequest` | `ClientId`, `AppointmentId`, `AppointmentRequestTypeId`, `AppointmentRequestStatusId`, `Comment` | zahtjev klijenta (pridruživanje, otkazivanje) |
| `RecurringAppointment` | `CoachId`, `TimeSlotId`, `AppointmentTypeId`, `IsActive` | N–N `Client` (`ClientRecurringAppointment`) |

Tijek: klijent traži termin (status `Pending`) ili se pridružuje / traži otkazivanje
(`AppointmentRequest`); trener ili administrator odobrava/odbija; `DeclineExpiredRequestsJob`
automatski odbija zahtjeve na koje nitko nije odgovorio prije početka termina. Ponavljajući termini
generiraju termine sljedećeg tjedna (`POST api/recurring-appointments/generate-next-week`, 201 kad je
napravljen barem jedan termin, 204 kad nijedan), a klijenti dobivaju e-mail s tjednim rasporedom. Klijent bez
kredita preskače se sam, ostali klijenti tog ponavljajućeg termina dobivaju termin (`RecurringCredits.Split`; do
23. 12. 2026. preskakao se cijeli termin). Generiraju se samo aktivni (`IsActive`) i neobrisani ponavljajući termini,
redom po datumu i vremenu (do 23. 12. 2026. i neaktivni). Isti izračun (`NextWeekPlan.BuildAsync`) daje
`GET api/recurring-appointments/next-week/preview`: `{ appointments: [{ startTime, endTime, type, clients,
clientsWithoutCredits, skipped: null | "NoCredits" | "SlotTaken" }], appointmentsToMake, credits }`. „Idući tjedan” je
sljedećih 7 dana od sutra (`DateExtensions.GetNextWeekday`). Krediti se broje kroz cijeli tjedan: klijent s jednim kreditom u dva
ponavljajuća termina dobiva samo prvi. Raspored e-mailom i pushom dobivaju samo klijenti koji su dobili termin,
preskočeni dobivaju uobičajeni e-mail i push o kreditima.

### 3.5 Treninzi, vježbe, predlošci, rekordi

| Entitet | Ključna polja | Veze |
|---|---|---|
| `Workout` | `Name`, `Description`, `ThumbnailUrl`, `VideoUrl`, `Muscles`, `SecondaryMuscles`, `IsTimed`, `PaceType`, `Category` | N–N `WorkoutType` (`WorkoutWorkoutType`) |
| `WorkoutType` (šifrarnik) | `Name`, `Description` | |
| `FavoriteWorkout` | `UserId`, `WorkoutId` | omiljene vježbe po korisniku |
| `Training` | `Name`, `Date`, `Note`, `IsCompleted`, `CompletedAt`, `StartedAt`, `EndedAt`, `HeartRateMin/Max/Average`, `HeartRateSource`, `SessionId`, `CreditTaken` (spremanje je skinulo kredit, vidi Krediti) | N–1 `Client`, 1–N `TrainingExercise` |
| `TrainingExercise` | `WorkoutId`, `Order`, `Note`, `IsSupersetWithPrevious` | 1–N `TrainingExerciseSet` |
| `TrainingExerciseSet` | `Order`, `Reps`, `Weight`, `IsDropSet`, `DurationSeconds`, `DistanceMeters` | |
| `TrainingTemplate` (+ `TrainingTemplateExercise`, `TrainingTemplateExerciseSet`) | ista struktura kao trening | dodjeljuje se klijentima |
| `PersonalRecord` | `ClientId`, `WorkoutId`, `TrainingId`, `Type`, `Value`, `Weight`, `Reps`, `AchievedAt` | računa `PersonalRecordService` |
| `ExternalActivity` | `ClientId`, `Source`, `SourceApp`, `ExternalId`, `ActivityType`, `StartedAt`, `EndedAt`, `DurationSeconds`, `DistanceMeters`, `ActiveEnergyKcal`, `Avg/MaxHeartRate` | aktivnosti iz Apple Health / Health Connect |

`SessionId` povezuje treninge klijenata koji treniraju u isto vrijeme s trenerom (`TrainingSessions`).

### 3.6 Praćenje klijenta

| Entitet | Ključna polja |
|---|---|
| `BodyMeasurement` | `Height`, `Weight`, `Shoulders`, `Chest`, `UpperArm`, `Waist`, `Thigh`, `Calves`, `Glutes`, `ClientId` |
| `FunctionalMovementScreen` | `DeepSquat`, `HurdleStep`, `InLineLunge`, `ActiveStraightLegRaise`, `TrunkStabilityPushUp`, `RotaryStability`, `ShoulderMobility`, `XTest`, `Description`, `ClientId` |
| `ClientGoal` | `Goal`, `CurrentBlock`, `Focus`, `NextAssessment`, `NextAssessmentDate`, `ClientId` |
| `MonthlyReview` | `Year`, `Month`, `Content`, `ClientId` (jedan po klijentu i mjesecu) |
| `RulesAcceptance` | `ClientId`, `UserId`, `Document`, `Version`, `AcceptedAt`, `IpAddress`, `UserAgent`, `GuardianName`, `IndependentTravelApproved` |

### 3.7 Prehrana

| Entitet | Ključna polja |
|---|---|
| `Recipe` | `Name`, `Content`, `PreparationMinutes`, `CookingMinutes`; N–N `Ingredient` (`RecipeIngredient`: `Quantity`, `MeasurementUnitId`) |
| `Ingredient` | `Name`, `Calories` |
| `MeasurementUnit` | `Name`, `Symbol` |

### 3.8 Chat

| Entitet | Ključna polja |
|---|---|
| `ChatConversation` | `CoachId`, `ClientId`, `IsEnabled`, `IsBlockedByClient`, `LastMessageAt` |
| `ChatMessage` | `ConversationId`, `SenderUserId`, `Type`, `EncryptedContent`, `KeyId`, `CreatedAt`, `ReadAt`, podaci o privitku, `WorkoutId` |
| `ChatAttachment` | `ConversationId`, `ContentType`, `KeyId`, kriptirani sadržaj |

Sadržaj poruka i slika je kriptiran (AES-256-GCM, vidi 6.5).

### 3.9 Plaćanja i proizvodi (ReViv Plus / stari shop)

| Entitet | Ključna polja |
|---|---|
| `Product` | `Name`, `Description`, `Price`, `IsActive`; 1–N `ProductImage` (`Source` – datoteka u `Uploads/Products/...`; tablica je ostala iz starog `POST api/products`, koji je uklonjen, i API je nigdje ne puni ni ne čita) |
| `Payment` | `Price`, `Quantity`, podaci kupca, `PaymentTypeId`, `PaymentStatusId`; N–N `Product` (`PaymentProduct`) |
| `PriceListProduct` | `StripeProductId`, `Code`, `Brand`, `NetQuantity`, `UnitOfMeasure`, `Barcode`, `Category`, `AnchorPrice`, `SortOrder` |
| `PriceListFile` | `FileName`, `Content` (CSV), `PublishedAt`, `Reason`, `PricesJson` |
| `TrainingPriceListFile` | Isto kao `PriceListFile`, za cjenik paketa treninga (`PricesJson` po šifri paketa); čuva se 30 dana |

### 3.10 Webshop (`shop.apex-performance.fit`)

| Entitet | Ključna polja |
|---|---|
| `ShopProduct` | `Name`, `Slug`, `Description`, `Category`, `Gender`, `Price`, `IsActive`, `SortOrder`, `Keywords`, `RelatedProductIds` |
| `ShopProductVariant` | `ProductId`, `Size`, `Color`, `Stock`, `SortOrder`, `IsDeleted` |
| `ShopProductImage` | `ProductId`, `ContentType`, `Data` (slika u bazi), `SortOrder` |
| `ShopOrder` | `Number`, `Status`, podaci kupca, `Subtotal`, `PromoCode`, `Discount`, `CustomerUserId`, `ClientDiscountPercent`, `ShippingPrice`, `Total`, `StripeSessionId`, `StripePaymentIntentId`, BoxNow paketomat i `BoxNowParcelId`, `HasStockIssue`, `PaidAt`, `ShippedAt`, povrati i sporovi |
| `ShopOrderItem` | `OrderId`, `VariantId`, `ProductName`, `VariantName`, `UnitPrice`, `UnitDiscount`, `Quantity` |
| `ShopPromoCode` (+ `ShopPromoCodeProduct`) | `Code`, `DiscountType`, `DiscountValue`, `ValidFrom`, `ValidUntil`, `MaxUses`, `IsActive`, `Note` |
| `ShopStockMovement` | `VariantId`, `Change`, `StockAfter`, `Reason`, `Note`, `OrderId` |
| `ShopStockAlert` | `VariantId`, `Email`, `NotifiedAt` |
| `ShopFavorite` | `UserId`, `ProductId`, `Size`, `Color` |
| `ShopConfig` | `ShippingPrice`, `FreeShippingFrom`, `ClientDiscountPercent`, `NotificationEmail` |
| `ShopStripeEvent` | `Id`, `Type`, `ReceivedAt` (idempotentnost webhooka) |

**Rezervacija zalihe** (`Features/Shop/ShopReservations.cs`): narudžba u statusu `Pending` drži svoje komade
dok joj Stripe link vrijedi (`HeldFor` = 70 min, link vrijedi 1 h); nema posebne tablice ni stupca.
Checkout pod `sp_getapplock` (u transakciji, jedan checkout u isto vrijeme) provjerava `Stock` minus
rezervirano; katalog (`inStock`, `fewLeft`), e-mailovi „ponovno na zalihi” i Skladište u administraciji
(`Held`) računaju isto. Plaćanje pretvara rezervaciju u prodaju (`ConfirmAsync` smanjuje `Stock`); istek,
`POST /api/shop/orders/{id}/abandon` (kupac se vratio sa Stripea, `CancelUrl` = `/kosarica?odustao={id}`) i
neuspjelo otvaranje Stripe sesije otkazuju narudžbu i time oslobađaju komade.
| `ShopVisitDay` | `Date`, `Path`, `Count` (statistika posjeta) |

### 3.11 Migracije

- EF Core migracije su u `Database/Migrations` (prva `20250627082856_Init00`, zadnja u vrijeme
  pisanja `20261229182102_Training credit taken` (na `Trainings` dodaje stupac `CreditTaken` bit, `false` za sve
  postojeće treninge; `Down` ga briše); prije nje `20261223215746_Training signature` (na `Trainings` dodaje prazne
  stupce `StartedBy`, `EndedBy` i `CompletedBy`, id korisnika koji je trening pokrenuo, završio i označio odrađenim; za
  starije treninge ih pri pokretanju popunjava `TrainingSignatureBackfillJob` iz temporalne povijesti `Trainings`:
  `UpdatedBy` verzije u kojoj je polje dobilo trenutnu vrijednost; vremena i status mijenjaju samo zahtjevi prijavljenih
  korisnika, ne pozadinski poslovi; puni samo prazna polja preko `ExecuteUpdate`, pa ne mijenja `UpdatedBy` ni povijest
  promjena);
  snapshot `ApexPerformanceContextModelSnapshot`).
  Jedna stara migracija (`20250828165828_RemovedCoachManyToMany00`) je isključena iz kompilacije u
  csproju.
- `ApexPerformanceContextFactory` (design-time) čita `DefaultConnection` iz lokalnog
  `appsettings.{Environment}.json` / `appsettings.json`, a ako ih nema koristi placeholder – u CI-ju
  `dotnet ef … --connection` ionako postavlja pravi connection string.
- Nova migracija lokalno:

  ```bash
  dotnet ef migrations add "Opis promjene" \
    --project src/ApexPerformance.API --startup-project src/ApexPerformance.API \
    --context ApexPerformanceContext --output-dir Database/Migrations
  ```

- Migracije se **automatski primjenjuju pri deployu** (`dotnet ef database update`, vidi
  [Deploy](#9-deploy)) – i na testu i na produkciji. Spajanje promjene sheme u `production` mijenja
  živu bazu nakon odobrenja deploya; migracije moraju biti ispravne i reverzibilne.
- Migracija `Enabled read committed snapshot` uključuje `READ_COMMITTED_SNAPSHOT` na bazi.

---

## 4. Moduli (Features)

Oznake u stupcu **Pristup**:

- `SA` = `SuperAdmin`, `Admin` = `Administrator`, `Coach`, `Client` – uloge (`Roles(...)`),
- `perm: X` – dozvola `UserPermissions.X`,
- `prijavljen` – bilo koji prijavljeni korisnik (handler filtrira po ulozi/vlasništvu),
- `anonimno` – `AllowAnonymous()`,
- `RL: x` – rate limit politika.

Sve rute počinju s `api/`. Ukupno 237 endpointa.

### 4.1 Administrators

Upravljanje administratorskim računima.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/administrators` | SA |
| POST | `api/administrators` | SA |
| PUT | `api/administrators/{id}` | SA |
| DELETE | `api/administrators/{id}` | SA |

### 4.2 Appointments

Termini, njihovi zahtjevi, statusi, tipovi, lokacije i ponavljajući termini. Odobravanje termina
skida kredite i šalje e-mail/push klijentima.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/appointments` | prijavljen |
| GET | `api/appointments/all` | prijavljen |
| GET | `api/appointments/by-day` | SA, Admin |
| GET | `api/appointments/status` | SA, Admin |
| GET | `api/appointments/my-requests` | Client |
| GET | `api/appointments/occupied` | Client |
| POST | `api/appointments` | perm: `CanCreateAppointment` (klijent samo za sebe i samo slobodan termin od sutra; u postojeći termin ulazi zahtjevom za pridruživanje) |
| DELETE | `api/appointments/{id}` | SA, Admin, Coach + perm: `CanDeleteAppointment`; trener samo termine koje vodi ili s njegovim klijentima. Soft delete pod zaključavanjem termina u jednoj transakciji; kao otkazivanje: klijentima termina (`ClientService.GetClientsByAppointmentId`) vraća po 1 kredit ako je termin bio `Approved` ili `InProgress` (`AppointmentStatusChanges.RefundsCredits`), a nakon commita `AppointmentDeletedJob` svima njima šalje push i e-mail "otkazan". Do 29. 12. 2026. brisanje nije vraćalo kredite ni obavještavalo (a `GetClientsByAppointmentId` je vraćao ID termina umjesto klijenata) |
| POST | `api/appointments/approve/{id}` | SA, Admin, Coach + perm: `CanApproveAppointment`; trener samo termine koje vodi ili s njegovim klijentima; dopušteni prijelazi statusa i krediti u `Utilities/AppointmentStatusChanges.cs` |
| POST | `api/appointments/decline/{id}` | SA, Admin, Coach + perm: `CanDeclineAppointment`; trener samo termine koje vodi ili s njegovim klijentima; dopušteni prijelazi statusa i krediti u `Utilities/AppointmentStatusChanges.cs` |
| POST | `api/appointments/progress/{id}` | SA, Admin, Coach + perm: `CanProgressAppointment`; trener samo termine koje vodi ili s njegovim klijentima; dopušteni prijelazi statusa i krediti u `Utilities/AppointmentStatusChanges.cs` |
| POST | `api/appointments/cancel/{id}` | SA, Admin, Coach + perm: `CanCancelAppointment`; trener samo termine koje vodi ili s njegovim klijentima; dopušteni prijelazi statusa i krediti u `Utilities/AppointmentStatusChanges.cs` |
| POST | `api/appointments/join/{id}` | SuperAdmin, Administrator, Coach (samo zahtjev za pridruživanje na čekanju) |

**AppointmentRequests** (zahtjevi za pridruživanje / otkazivanje):

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/appointment-requests` | prijavljen |
| GET | `api/appointment-requests/pending` | prijavljen |
| POST | `api/appointment-requests/join/{id}` | prijavljen |
| POST | `api/appointment-requests/cancelation/{id}` | prijavljen |
| POST | `api/appointment-requests/approve/{id}` | SA, Admin, Coach |
| POST | `api/appointment-requests/decline/{id}` | SA, Admin, Coach |

**Promjene statusa termina jedna po jedna (`Utilities/AppointmentLock.cs`).** Pod istim zaključavanjem rade
`POST api/appointments/cancel/{id}`, `decline/{id}`, `approve/{id}` i `progress/{id}` te
`POST api/appointment-requests/approve/{id}` (zahtjev za otkazivanje i za pridruživanje) i `decline/{id}`,
`POST api/appointments/join/{id}`, te posao
`DeclineExpiredRequestsJob` (termin po termin, status ponovno pročitan nakon zaključavanja, pa ne odbija termin ni
zahtjev koji je u međuvremenu odobren). Svaki prvo uzima
SQL Server application lock `appointment-<id>` (`sp_getapplock`, Exclusive, vlasnik je sesija, čeka najviše 15 s;
ako ga ne dobije, baca grešku i ništa ne mijenja), zatim otvara transakciju i tek onda čita termin, klijente i
status zahtjeva te odlučuje (`AppointmentStatusChanges`). Lock se uzima prije transakcije jer su Appointments i
Clients temporal tablice: transakcija otvorena prije čekanja ne bi smjela spremiti termin koji je prvi zahtjev
upravo promijenio. Status, krediti (`AddClientsCredits`/`RemoveClientsCredits`) i audit log (`SaveChangesAsync`)
commitaju se zajedno; greška usred toka (provjereno za pad povrata kredita) ne ostavlja ništa napola promijenjeno.
Hangfire poslovi, push i e-mailovi idu nakon commita. `RemoveClientsCredits` više sam ne obavještava: vraća
klijente kojima je ostao jedan kredit, a `NotifyLowCredits` im šalje e-mail i push o niskom stanju – u
`ApproveAppointment` nakon commita, u ostalim tokovima (bez transakcije) odmah nakon spremanja kredita. Drugi zahtjev za isti termin čeka i zatim vidi novo
stanje: ponovno odobrenje istog zahtjeva i izravno otkazivanje otkazanog termina vraćaju `AlreadyChanged`, drugi
zahtjev za već otkazan termin označi se odobrenim bez povrata, pokretanje otkazanog termina se odbija, a odobreni
zahtjev se više ne može odbiti. Zahtjev za pridruživanje odobren dvaput (i preko `join` i preko
`appointment-requests/approve`) upiše klijenta jednom i naplati jedan kredit, drugo odobrenje vraća
`AlreadyChanged`; odbijeni zahtjev za pridruživanje ne može se naknadno odobriti. Na bazi koja nije relacijska (InMemory u testima) nema transakcije ni
zaključavanja. Uz termin se zaključavaju i njegovi
klijenti (i oni sa zahtjevom za taj termin), nakon termina, po redu ID-a i prije transakcije; kreiranje termina i
generiranje rasporeda zaključavaju samo klijente (`BeginForClientsAsync`). Tako se krediti istog klijenta ne
pregaze ni kad se istovremeno mijenjaju preko dva različita termina.

**AppointmentStatuses, AppointmentTypes, AppointmentLocations**:

| Metoda | Ruta | Pristup |
|---|---|---|
| GET / POST | `api/appointment-statuses` | SA, Admin |
| PUT | `api/appointment-statuses/{id}` | SA, Admin |
| GET | `api/appointment-types` | prijavljen |
| POST | `api/appointment-types` | SA, Admin |
| PUT | `api/appointment-types/{id}` | SA, Admin |
| GET / POST | `api/appointment-locations` | SA |
| PUT / DELETE | `api/appointment-locations/{id}` | SA (brisanje je soft delete) |

**RecurringAppointments**:

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/recurring-appointments` | prijavljen |
| POST | `api/recurring-appointments` | perm: `CanCreateRecurringAppointment` |
| PUT / DELETE | `api/recurring-appointments/{id}` | SA, Admin, Coach |
| POST | `api/recurring-appointments/{id}/activity` | SA, Admin, Coach |
| POST | `api/recurring-appointments/generate-next-week` | Coach |
| GET | `api/recurring-appointments/next-week/preview` | Coach – što bi generiranje napravilo, bez promjena (`NextWeekPlan`) |

### 4.3 AuditLogs

Povijest promjena (tko je što promijenio i kada).

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/audit-logs` | SA |

### 4.4 Authentication

| Metoda | Ruta | Pristup |
|---|---|---|
| POST | `api/authentication/login` | anonimno, RL: `login` |
| POST | `api/authentication/logout` | anonimno (gasi sesiju valjanog tokena, uvijek briše kolačić `__Host-apex_session`) |
| POST | `api/authentication/forgot-password` | anonimno, RL: `password-reset` |
| POST | `api/authentication/change-username` | prijavljen |
| POST | `api/authentication/mail-confirmation` | prijavljen |

### 4.5 BackgroundJobs

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/background-jobs/dashboard-token` | SA (token za `/jobs`) |

### 4.6 BodyMeasurements

Mjerenja tijela klijenta; klijent dobiva push (`body_measurement`) osim ako `NotifyClient` nije
`false`. Visina se traži samo kod prvog mjerenja.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/body-measurements` | prijavljen |
| POST | `api/body-measurements` | SA, Admin, Coach + perm: `CanCreateBodyMeasurement`; trener samo za svoje klijente |
| PUT | `api/body-measurements/{id}` | SA, Admin, Coach + perm: `CanUpdateBodyMeasurement`; trener samo za svoje klijente |
| DELETE | `api/body-measurements/{id}` | SA, Admin, Coach + perm: `CanDeleteBodyMeasurement`; trener samo za svoje klijente |

### 4.7 Chat

Chat trener ↔ klijent (samo između povezanih trenera i klijenata; administratori ne čitaju
razgovore). Poruke se šalju REST-om, a isporučuju uživo preko SignalR huba. Detalji u
`docs/CHAT_API.md`.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/chat/contacts` | Coach, Client |
| GET | `api/chat/conversations` | Coach, Client |
| POST | `api/chat/conversations` | Coach (uključi/isključi chat s klijentom) |
| POST | `api/chat/conversations/start` | Client |
| GET | `api/chat/conversations/{id}/messages` | Coach, Client |
| POST | `api/chat/conversations/{id}/messages` | Coach, Client, RL: `chat-messages` |
| POST | `api/chat/conversations/{id}/images` | Coach, Client, RL: `chat-messages`, upload |
| GET | `api/chat/conversations/{id}/attachments/{attachmentId}` | Coach, Client |
| POST | `api/chat/conversations/{id}/read` | Coach, Client |
| POST | `api/chat/conversations/{id}/block` | Client |
| POST | `api/chat/conversations/{id}/report` | Coach, Client, RL: `chat-reports` |
| GET | `api/chat/unread-count` | Coach, Client |

### 4.8 ClientGoals

Cilj i plan klijenta; klijent dobiva push (`client_goal`) pri promjeni.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/client-goals/{clientId}` | SA, Admin, Coach |
| GET | `api/client-goals/my` | Client |
| PUT | `api/client-goals/{clientId}` | SA, Admin, Coach |

### 4.9 Clients

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/clients` | SA, Admin, Coach (demo klijente vidi samo demo trener i SA, vidi 3.3) |
| GET | `api/clients/current-client` | prijavljen (podaci prijavljenog klijenta, paket, `isLocked`) |
| GET | `api/clients/credits` | SA, Admin |
| GET | `api/clients/coach/{id}` | SA, Admin, Coach (bez demo klijenata osim za demo trenera i SA) |
| POST | `api/clients/coaches` | perm: `CanGetClients` |
| POST | `api/clients` | SA, Admin, Coach + perm: `CanCreateClient` |
| PUT | `api/clients/{id}` | SA, Admin, Coach + perm: `CanUpdateClient` (uključuje kredite); trener samo za svoje klijente |
| DELETE | `api/clients/{id}` | SA, Admin, Coach + perm: `CanDeleteClient`; trener samo za svoje klijente |
| POST | `api/clients/{id}/send-credentials` | SA, Admin, Coach + perm: `CanUpdateClient`; trener samo za svoje klijente. Ponovno šalje mail s pristupnim podacima (novi link za postavljanje lozinke, vrijedi 72 h); neaktivan klijent → 404 |

### 4.10 Coaches

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/coaches/all` | SA, Admin |
| GET | `api/coaches/client` | prijavljen (treneri prijavljenog klijenta) |
| GET | `api/coaches/current-coach` | prijavljen |
| POST | `api/coaches` | SA, Admin |
| PUT / DELETE | `api/coaches/{id}` | SA, Admin |
| POST | `api/coaches/{id}/assign-clients` | SA, Admin |
| POST | `api/coaches/{id}/send-credentials` | SA, Admin. Ponovno šalje mail s pristupnim podacima (novi link za postavljanje lozinke, vrijedi 72 h); neaktivan trener → 404 |

### 4.11 Dashboard

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/dashboard/today` | SA, Admin, Coach (pregled dana) |
| GET | `api/statistics/administrator` | SA, Admin |
| GET | `api/statistics/client-report` | prijavljen |

### 4.12 ExternalActivities

Aktivnosti koje telefon klijenta pročita iz Apple Health / Health Connect. Spremaju se po
`ExternalId` (ponovno slanje ažurira). Aktivnost koja pokriva više od pola označenog vremena Apex
treninga smatra se tim treningom.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/external-activities` | prijavljen (klijent svoje, trener svojih klijenata, admin sve) |
| PUT | `api/external-activities` | Client |
| DELETE | `api/external-activities/{id}` | Client |

### 4.13 Fcm

Registracija FCM tokena uređaja i slanje obavijesti.

| Metoda | Ruta | Pristup |
|---|---|---|
| POST | `api/fcm-tokens` | prijavljen |
| GET | `api/fcm-tokens` | SA, Admin |
| POST | `/api/notifications/send` | SA (proizvoljan naslov i tekst bilo kojem korisniku; aplikacije ga ne koriste) |

### 4.14 FunctionalMovementScreens

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/functional-movement-screens` | prijavljen |
| POST | `api/functional-movement-screens` | SA, Admin, Coach (trener samo za svoje klijente) |
| PUT | `api/functional-movement-screens/{id}` | SA, Admin, Coach (trener samo za svoje klijente) |
| DELETE | `api/functional-movement-screens/{id}` | SA, Admin, Coach (trener samo za svoje klijente) |

### 4.15 Ingredients, MeasurementUnits, Recipes (prehrana)

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/ingredients` | prijavljen |
| POST | `api/ingredients` | SA, Admin, Coach |
| PUT | `api/ingredients/{id}` | SA, Admin, Coach |
| DELETE | `api/ingredients/{id}` | SA |
| GET | `api/measurement-units` | prijavljen |
| POST | `api/measurement-units` | SA, Admin, Coach |
| PUT | `api/measurement-units/{id}` | SA, Admin, Coach |
| DELETE | `api/measurement-units/{id}` | SA |
| GET | `api/recipes` | prijavljen |
| POST | `api/recipes` | SA, Admin, Coach |
| PUT | `api/recipes/{id}` | SA, Admin, Coach |

(`Recipes/DeleteRecipe.cs` je prazna klasa, endpoint za brisanje recepta ne postoji.)

### 4.16 Inquiries

Upit za online ili individualni coaching s landing stranice web aplikacije; šalje se na e-mail
studija (`Inquiries:Email`), odgovor ide izravno posjetitelju.

| Metoda | Ruta | Pristup |
|---|---|---|
| POST | `api/inquiries` | anonimno, RL: `inquiries` |

### 4.17 LiveActivities

ActivityKit tokeni iPhonea za Live Activity treninga (vidi `docs/LIVE_ACTIVITY_PUSH.md`).

| Metoda | Ruta | Pristup |
|---|---|---|
| PUT | `api/live-activity-tokens` | prijavljen |
| POST | `api/live-activity-tokens/remove` | prijavljen |

### 4.18 Logs

Čitanje Serilog datoteka iz foldera `Logs` (greške grupirane po uzroku, svi zapisi jednog zahtjeva).

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/logs` | SA |
| GET | `api/logs/request` | SA |

### 4.19 MonthlyReviews

Mjesečni osvrt trenera za klijenta (jedan po klijentu i mjesecu); klijent dobiva push
(`monthly_review`).

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/monthly-reviews` | prijavljen |
| PUT | `api/monthly-reviews` | SA, Admin, Coach |
| DELETE | `api/monthly-reviews/{id}` | SA, Admin, Coach |

### 4.20 Notifications

Popis obavijesti u aplikaciji (zadnjih 100). Vidi `docs/NOTIFICATIONS_API.md`.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/notifications` | prijavljen |
| GET | `api/notifications/unread-count` | prijavljen |
| POST | `api/notifications/{id}/read` | prijavljen |
| POST | `api/notifications/read-all` | prijavljen |
| DELETE | `api/notifications/read` | prijavljen (briše pročitane) |

### 4.21 Payments

Stripe Checkout sesije (Apex Performance i ReViv Plus Stripe račun).

| Metoda | Ruta | Pristup |
|---|---|---|
| POST | `api/payments` | anonimno |
| POST | `api/payments/reviv-plus` | anonimno |
| GET | `api/payments/checkout-session/{sessionId}` | anonimno |

### 4.22 Permissions, Roles, Users

Upravljanje korisnicima, ulogama i dozvolama – samo super admin (osim registracije).

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/permissions` | SA |
| POST / DELETE | `api/permissions/{roleId}` | SA (dodaj / ukloni dozvole ulozi) |
| GET / POST | `api/roles` | SA |
| PUT / DELETE | `api/roles/{id}` | SA |
| GET | `api/roles/{id}/permissions` | SA |
| POST | `api/roles/add-user` | SA |
| GET / POST | `api/users` | SA |
| PUT / DELETE | `api/users/{id}` | SA; brisanje odjavljuje korisnika i onemogućuje mu prijavu, vlastiti račun ne može se obrisati (`1101`) |
| GET | `api/users/{id}/roles` | SA |
| POST | `api/users/register` | anonimno, RL: `registration` (+ globalni limit) |
| POST | `api/users/reset-password` | prijavljen ili token iz linka za lozinku (jedini endpoint na kojem taj token vrijedi). Odjavljuje sve ostale prijave korisnika |

Registracija šalje dobrodošlicu korisniku i obavijest studiju (`NewRegistrationEmail`) kroz Hangfire.

### 4.23 PersonalRecords

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/personal-records` | SA, Admin, Coach, Client (klijent samo svoje) |

### 4.24 PriceLists (ReViv Plus cjenik)

Dnevni cjenik ReViv Plus webshopa (CSV s trenutnim i baznim cijenama iz Stripea), objavljuje se
automatski i pri promjeni cijene u Stripeu.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/price-lists/reviv-plus` | anonimno (cjenici zadnjih 30 dana) |
| GET | `api/price-lists/reviv-plus/files/{fileName}` | anonimno |
| GET / PUT | `api/price-lists/reviv-plus/products` | SA, Admin |
| POST | `api/price-lists/reviv-plus/publish` | SA, Admin |
| POST | `api/price-lists/reviv-plus/stripe-webhook` | anonimno (Stripe potpis) |
| GET | `api/price-lists/trainings/packages` | anonimno (paketi treninga s cijenom i baznom cijenom, datum bazne cijene) |
| GET | `api/price-lists/trainings`, `api/price-lists/trainings/files/{fileName}` | anonimno (cjenici treninga zadnjih 30 dana, CSV) |
| POST | `api/price-lists/trainings/publish` | SA, Admin |

**Cjenik treninga** (`Features/PriceLists/TrainingPriceList.cs`): paketi (8, 10 i 12 treninga) s cijenom i
baznom cijenom zapisani su u `TrainingPriceListService.Packages` – cijena se mijenja tamo i deployem.
Cjenik (isti CSV format kao ReViv Plus, `PriceListCsv`; jedinica „trening”, cijena po treningu, najniža cijena u
zadnjih 30 dana) objavljuje se svaki dan u 7:30, a pri startu aplikacije ako se cijene razlikuju od zadnje
datoteke, ako se promijenila bazna cijena ili datum bazne cijene, ili ako datoteke još nema. Naslovnica weba čita pakete iz `packages`, a stranica `/cjenici` popis datoteka.
Webshop nema baznih cijena ni cjenika.

### 4.25 Products (ReViv Plus proizvodi)

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/products` | SA, Admin |
| PUT / DELETE | `api/products/{id}` | SA, Admin |
| POST | `api/products/{id}/activity` | SA, Admin |
| GET | `api/products/public` | anonimno |
| POST | `api/products/stripe` | anonimno (proizvodi i cijene iz Stripea) |

### 4.26 Profile

| Metoda | Ruta | Pristup |
|---|---|---|
| GET / PUT | `api/profile` | prijavljen |
| GET / PUT / DELETE | `api/profile/picture` | prijavljen (PUT je upload; tip slike se prepoznaje iz sadržaja) |
| GET | `api/users/{userId}/picture` | prijavljen |

### 4.27 Rules

Prihvaćanje pravila suradnje za individualne treninge (`PrivateCoaching`). Vidi `docs/RULES_API.md`.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/rules` | Client |
| POST | `api/rules/accept` | Client |
| GET | `api/rules/acceptances` | SA, Admin, Coach |

### 4.28 ShippingProviders (BoxNow)

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/shipping-providers/box-now/reviv-plus/create-order/{sessionId}` | anonimno (pošiljku stvara samo za plaćen checkout i samo jednom; id pošiljke se pamti u metapodacima Stripe plaćanja, ponovni posjet samo vraća narudžbu) |

Nakon plaćene Stripe sesije kreira BoxNow dostavu, e-mailom šalje PDF naljepnicu i podsjetnik za
fiskalizaciju (`FiscalizationReminderEmail`).

### 4.29 Shop (webshop)

Webshop s varijantama (veličina, boja) i zalihom, plaćanje Stripe Checkoutom, dostava u BoxNow
paketomat. Administracija: `SuperAdmin` i `Administrator` (`ShopAdmin.Roles`). Vidi
`docs/SHOP_API.md`.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/shop/products`, `api/shop/products/{slug}`, `api/shop/images/{id}`, `api/shop/settings` | anonimno |
| POST | `api/shop/checkout` | anonimno, RL: `shop-checkout` |
| POST | `api/shop/promo-codes/check` | anonimno, RL: `shop-promo-check` |
| GET | `api/shop/orders/{id}` | anonimno (uz `sessionId`) |
| POST | `api/shop/stock-alerts` | anonimno, RL: `shop-promo-check` |
| POST | `api/shop/contact` | anonimno, RL: `shop-contact` |
| POST | `api/shop/visits` | anonimno, RL: `shop-visits` |
| GET | `api/shop/share/{slug}`, `api/shop/sitemap.xml` | anonimno |
| POST | `api/shop/stripe/webhook` | anonimno (Stripe potpis) |
| POST | `api/shop/login` | anonimno, RL: `login` (račun aplikacije, zasebna shop sesija) |
| GET | `api/shop/me`, `api/shop/my-orders` | prijavljen |
| GET / PUT / DELETE | `api/shop/favorites`, `api/shop/favorites/{productId}` | prijavljen |
| POST | `api/shop/favorites/merge` | prijavljen |
| GET / POST | `api/shop/admin/products` | SA, Admin |
| PUT / DELETE | `api/shop/admin/products/{id}` | SA, Admin |
| POST / PUT | `api/shop/admin/products/{id}/images` | SA, Admin |
| DELETE | `api/shop/admin/products/{id}/images/{imageId}` | SA, Admin |
| GET | `api/shop/admin/orders` | SA, Admin |
| PUT | `api/shop/admin/orders/{id}/status` | SA, Admin |
| GET / POST | `api/shop/admin/promo-codes` | SA, Admin |
| PUT / DELETE | `api/shop/admin/promo-codes/{id}` | SA, Admin |
| GET | `api/shop/admin/stock` | SA, Admin |
| POST | `api/shop/admin/stock/{variantId}` | SA, Admin |
| GET | `api/shop/admin/stock/{variantId}/movements` | SA, Admin |
| GET / PUT | `api/shop/admin/settings` | SA, Admin |
| GET | `api/shop/admin/stats` | SA, Admin |

Checkout uvijek provjerava cijene i zalihu u bazi (nikad ne vjeruje pregledniku), sprema narudžbu u
stanju čekanja i otvara Stripe Checkout. Klijenti studija prijavljeni u shop dobivaju popust
(`ShopConfig.ClientDiscountPercent`).


### 4.30 TimeSlots

Vremenski slotovi i dostupnost trenera.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/time-slots` | Coach |
| GET | `api/time-slots/all` | SA, Admin |
| POST | `api/time-slots` | SA, Admin, Coach |
| POST | `api/time-slots/coach` | SA, Admin |
| POST | `api/time-slots/available` | prijavljen |
| GET | `api/time-slots/recurring/available/{id}` | prijavljen |
| POST | `api/time-slots/{timeSlotId}/coach/{coachId}/activity` | SA, Admin, Coach |

`GET api/time-slots/all` (popis za administratore) za svaki slot vraća `Status`: `true` dok ga barem jedan
trener nudi (`CoachTimeSlot.IsActive`), inače `false` (i kad ga nijedan trener nema). Aktivnost se i dalje
mijenja po treneru.

### 4.31 TrainingTemplates

| Metoda | Ruta | Pristup |
|---|---|---|
| GET / POST | `api/training-templates` | SA, Admin, Coach |
| PUT / DELETE | `api/training-templates/{id}` | SA, Admin, Coach |
| POST | `api/training-templates/{id}/assign` | SA, Admin, Coach (kreira trening za svakog klijenta) |

### 4.32 Trainings

Treninzi klijenata. Kreiranje i izmjena šalju klijentu push (`training`), start/kraj pokreću Live
Activity i podsjetnik za završetak. Vidi `docs/TRAININGS_API.md` i `docs/TRAINING_HEART_RATE_API.md`.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/trainings` | prijavljen |
| GET | `api/trainings/{id}/session` | prijavljen |
| POST | `api/trainings` | SA, Admin, Coach – s `sessionId` samo trener tog klijenta (`1101`); push klijentu samo uz `notifyClient: true`; skida 1 kredit (`credit` u odgovoru, vidi Krediti) |
| PUT / DELETE | `api/trainings/{id}` | SA, Admin, Coach – dodavanje u sesiju (novi `sessionId`) samo trener tog klijenta; DELETE vraća kredit koji je trening skinuo (`creditReturned`) |
| PUT | `api/trainings/{id}/completion` | SA, Admin, Coach |
| PUT | `api/trainings/{id}/times` | SA, Admin, Coach – samo trener tog klijenta (`TrainingAccess.IsCoachOfClient`), inače 400 s kodom `1101` |
| PUT | `api/trainings/{id}/heart-rate` | Client |
| POST | `api/trainings/import` | Client – samo trener prijavljen kao klijent (vlastiti treninzi iz .xlsx/.csv) |
| GET | `api/trainings/import/template` | Client – samo trener prijavljen kao klijent (Excel predložak) |
| GET | `api/training-alerts?day=YYYY-MM-DD` | SA, Admin – sumnjivi treninzi dana (hrvatsko vrijeme, bez `day` danas) |

Vidljivost (`TrainingAccess.GetVisibleTrainings`): klijent vidi svoje odrađene i započete treninge, trener
prijavljen kao klijent (`TrainingAccess.IsCoachInOwnClientProfile`: token ima samo ulogu Client, a korisnik je
trener u bazi) vidi sve svoje, i planirane. Uvoz: `TrainingImport.cs` (čitanje datoteke `TrainingImportFile`,
pravila `TrainingImportPlan`) i `ImportTrainings.cs`; bez migracije, sprema u postojeće tablice treninga.

Sumnjivi treninzi (`Utilities/TrainingAlerts.cs`, unit testovi `TrainingAlertsTests`; upit `TrainingAlertsQuery` u
`GetTrainingAlerts.cs`): treninzi dana (dan početka, inače `Date`) ili stvoreni tog dana koji su možda spremljeni
greškom. Razlozi: `two-trainings-one-day` (klijent ima više treninga isti dan), `completed-in-session-without-times`
(u sesiji, završen bez početka i kraja), `not-saved-by-coach` (nije ga spremio klijentov trener ni sam klijent, npr.
superadmin), `added-late-to-session` (dodan u sesiju više od 10 min nakon početka, s početkom sesije ±1 s, dok su
drugi treninzi sesije spremljeni ranije). Samo se javljaju, ništa se ne mijenja ni ne blokira. Uvedeno nakon
21. 12. 2026. (sesija dvaju klijenata spremljena s računa superadmin, jedan pokrenut, drugi označen završenim).

### 4.33 UserSessions

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/user-sessions` | SA, Coach (trener samo svoje klijente) |
| GET | `api/user-sessions/{userId}` | SA, Coach |
| POST | `api/user-sessions/{sessionId}/revoke` | SA |

### 4.34 Workouts

Vježbe, tipovi vježbi, favoriti, prijedlozi i uvoz iz Excela (uvoz se obrađuje u Hangfireu, uz
prijevod preko Google Translatea i e-mail sa sažetkom; jezici HR, EN, IT). Vidi
`docs/WORKOUT_CATEGORIES_API.md`, `docs/WORKOUT_MUSCLES_API.md`, `docs/SUGGESTED_WORKOUTS_API.md`.

| Metoda | Ruta | Pristup |
|---|---|---|
| GET | `api/workouts` | prijavljen (klijent prema planu) |
| GET | `api/workouts/{id}` | prijavljen |
| POST | `api/workouts` | SA, Admin, Coach |
| PUT / DELETE | `api/workouts/{id}` | SA, Admin, Coach |
| GET | `api/workouts/suggested` | SA, Admin, Coach |
| POST | `api/workouts/guess-muscles` | SA, Admin, Coach |
| POST | `api/workouts/import` | SA, Admin, Coach, upload |
| PUT / DELETE | `api/workouts/{id}/favorite` | prijavljen |
| GET | `api/workout-types` | prijavljen |
| POST | `api/workout-types` | SA, Admin |
| PUT / DELETE | `api/workout-types/{id}` | SA, Admin |

### 4.35 Ostalo

| Metoda | Ruta | Pristup |
|---|---|---|
| POST | `api/test` | SA (`Features/RunTest.cs`) |

---

## 5. Pozadinski poslovi (Hangfire)

Hangfire koristi SQL Server (shema `hangfire`), redove `default` i `critical`, dashboard na `/jobs`.
Ponavljajući poslovi se registriraju u `Program.cs` pri svakom startu (`RecurringJob.AddOrUpdate`).
Vremena su po hrvatskom vremenu (`Europe/Zagreb` / `Central European Standard Time`) gdje je tako
navedeno.

### 5.1 Ponavljajući poslovi

| Posao (Job ID) | Cron | Vremenska zona | Što radi |
|---|---|---|---|
| `DeclineExpiredRequestsJob` (`decline-expired-requests`) | `0,30 5-20 * * *` | HR | Odbija neodgovorene zahtjeve čiji je termin počeo (termini `Pending`, zahtjevi za otkazivanje/pridruživanje `Pending` ili `InProgress`) |
| `DeclineExpiredRequestsJob` (`decline-expired-requests-21h`) | `0 21 * * *` | HR | Isto, zadnje pokretanje u danu |
| `MonthlyReviewReminderJob` (`monthly-review-reminder`) | `0 9 25,28 * *` | HR | Push trenerima za klijente bez mjesečnog osvrta za tekući mjesec (`monthly_review_reminder`) |
| `ErrorAlertJob` (`error-alerts`) | `*/10 * * * *` | UTC | E-mail s novim greškama iz `Logs` (i neuspjelih noćnih backupa, izvor `ApexBackup`); najviše jedan e-mail po pokretanju, do 20 stavki; ignorira prekinute zahtjeve. Uključen izvan `Development`/`Test` osim ako `ErrorAlerts:Enabled` kaže drukčije |
| `TrainingAlertJob` (`training-alerts`) | `30 22 * * *` | HR | E-mail sa sumnjivim treninzima tog dana (`TrainingAlerts`, isti popis kao `GET api/training-alerts`); ništa ako ih nema. Uključen izvan `Development`/`Test` osim ako `TrainingAlerts:Enabled` kaže drukčije |
| `ShopOrderSyncJob` (`shop-order-sync`) | `*/5 * * * *` | UTC | Potvrđuje plaćene shop narudžbe čiji kupac se nije vratio u shop i otkazuje istekle checkoute |
| `PriceListJob` (`reviv-plus-price-list`) | `30 7 * * *` | HR | Objavljuje dnevni ReViv Plus cjenik |
| `PriceListJob` (`reviv-plus-price-list-check`) | `45 7 * * *` | HR | Ako cjenik još nije objavljen, šalje alert e-mail (`PriceList:ReVivPlus:AlertEmail`) |
| `TrainingPriceListJob` (`apex-training-price-list`) | `30 7 * * *` | HR | Objavljuje dnevni cjenik paketa treninga (pri startu briše stare poslove `apex-shop-price-list*`) |
| `TrainingPriceListJob` (`apex-training-price-list-check`) | `45 7 * * *` | HR | Ako cjenik treninga još nije objavljen, šalje alert e-mail (`PriceList:Trainings:AlertEmail`) |

### 5.2 Jednokratni / odgođeni poslovi

| Posao | Kada | Što radi |
|---|---|---|
| `AppointmentReminderJob` | 2 h prije odobrenog termina | Push klijentima (`appointment_reminder`). Jedan posao po terminu, nova satnica zamjenjuje stari; pri startu `ScheduleUpcoming` zakazuje podsjetnike koji nedostaju |
| `TrainingEndReminderJob` | 1 h nakon starta treninga | Push treneru koji je pokrenuo trening, ako još traje (`training_end_reminder`); trening se ne završava automatski |
| `LiveActivityPushJob` | Nakon starta, kraja, izmjene ili brisanja treninga | Start/update/end Live Activityja na iPhoneima klijenta i trenera |
| `TrainingPriceListService.PublishIfPricesChangedAsync` | Pri startu | Nova datoteka cjenika treninga ako se cijene promijenile ili je još nema |
| `TrainingNotificationJob` | Trener doda/izmijeni trening | Push klijentu (`training`) |
| `AppointmentDeletedJob` | Nakon commita brisanja termina (`DELETE api/appointments/{id}`) | Klijentima obrisanog termina push `appointment_updated` i e-mail `ClientAppointmentStatusEmail` sa statusom `Canceled` (termin u bazi zadržava zadnji status) |
| `PackageReminderJob` | Uz e-mail o niskim/nultim kreditima | Push `package_reminder` ("Paket uskoro istječe" / "Paket je istekao") |
| `EmailJob` (`IEmailJob`) | Na zahtjev | Slanje e-maila dobrodošlice |
| `WorkoutMusclesJob.FillMissingAsync` | Pri startu | Popunjava mišiće vježbi dodanih prije uvođenja mišića (pogađa iz naziva) |
| `IPersonalRecordService.CalculateMissingRecordsAsync` | Pri startu | Računa osobne rekorde za treninge prije uvođenja rekorda |
| Ostalo iz endpointa | Na zahtjev | E-mailovi (registracija, krediti, uvoz vježbi…), push mjerenja/ciljeva/osvrta, obrada uvoza vježbi |

---

## 6. Obavijesti i e-mail

### 6.1 EmailService

`Services/Implementation/EmailService.cs` (`IEmailService`) šalje e-mail preko **MailKit SMTP**
klijenta (postavke `MailConfiguration:Host`, `Port`, `Username`, `Password`, pošiljatelj
`MailConfiguration:FromName` / `FromAddress`). Predlošci se čitaju iz foldera `Templates`
(kopiraju se u output i publish), a placeholderi `{{Ime}}` zamjenjuju se `string.Replace`-om.
Linkovi se grade iz `WebAppUrl` (npr. `/authentication/reset-password?token=…`, `/admin/dashboard`).

Metode: `SendAppointmentStatus`, `SendAppointmentRequestEmail`, `SendForgotPasswordEmail`,
`SendWelcomeEmail`, `SendResetPasswordEmail`, `SendCredentialsEmail`, `SendCancelationRequest`,
`SendJoinRequest`, `SendWeekAppointmentsSchedule`, `SendLowCreditsAlertEmail`, `SendNoCreditsEmail`,
`SendJoinedAppointmentEmail`, `SendBoxNowPdfLabel`, `SendFiscalizationReminderEmail`,
`SendWorkoutsImportFinishedEmail`, `SendErrorAlertEmail`, `SendShopEmail` (HTML generiran u kodu,
`ShopEmails`; opcionalni reply-to i privitak), `SendInquiryEmail`, `SendNewRegistrationEmail`,
`SendPriceListAlertEmail`, `SendTrainingPriceListAlertEmail`.

### 6.2 Predlošci (`Templates/`)

| Predložak | Placeholderi | Kada |
|---|---|---|
| `WelcomeEmail.html` | `{{Username}}`, `{{SetPasswordLink}}` | Registracija |
| `CredentialsEmail.html` | `{{Username}}`, `{{SetPasswordLink}}`, `{{ForgotPasswordLink}}`, `{{LinkValidHours}}` | Admin/trener kreira klijenta ili trenera |
| `ForgotPasswordEmail.html` | `{{Username}}`, `{{ResetPasswordLink}}` | Zaboravljena lozinka |
| `ResetUserPasswordEmail.html` | `{{Username}}` | Reset lozinke |
| `NewRegistrationEmail.html` | `{{Name}}`, `{{Email}}`, `{{Phone}}`, `{{ClientsLink}}` | Studiju o novoj registraciji |
| `InquiryEmail.html` | `{{Program}}`, `{{Name}}`, `{{Email}}`, `{{Phone}}`, `{{Message}}` | Upit s landing stranice |
| `ClientAppointmentStatusEmail.html` | `{{ClientFullName}}`, `{{Description}}`, `{{AppointmentTime}}` | Promjena statusa termina |
| `NewAppointmentRequestEmail.html` | `{{CoachFullName}}`, `{{Clients}}`, `{{AppointmentTime}}`, `{{DashboardLink}}` | Novi zahtjev za termin (treneru) |
| `JoinRequestEmail.html` | `{{ClientFullName}}`, `{{CoachFullName}}`, `{{Clients}}`, `{{Day}}`, `{{StartTime}}`, `{{EndTime}}`, `{{DashboardLink}}` | Zahtjev za pridruživanje |
| `CancelationRequestEmail.html` | isto kao `JoinRequestEmail` | Zahtjev za otkazivanje |
| `ClientJoinedAppointmentEmail.html` | `{{ClientFullName}}`, `{{JoiningClientFullName}}`, `{{AppointmentTime}}` | Drugi klijent se pridružio terminu |
| `WeekAppointmentsSchedule.html` | `{{Username}}`, `{{Schedule}}` | Generiranje termina sljedećeg tjedna |
| `LowCreditsAlertEmail.html` | `{{ClientFullName}}` | 1 preostali kredit |
| `NoCreditsEmail.html` | `{{ClientFullName}}` | 0 kredita |
| `WorkoutsImportEmail.html` | `{{Username}}`, `{{Summary}}`, `{{WorkoutsLink}}` | Završen uvoz vježbi |
| `FiscalizationReminderEmail.html` | `{{CheckoutSessionId}}`, `{{OrderDate}}`, `{{TotalAmount}}`, `{{Currency}}`, `{{PaymentMethod}}`, `{{PaymentStatus}}`, `{{BillingName}}`, `{{BillingPostalCode}}`, `{{BillingCity}}`, `{{BillingCountry}}` | ReViv Plus narudžba (podsjetnik za fiskalizaciju) |

### 6.3 Push obavijesti (FCM)

- Firebase Admin SDK, inicijaliziran u `Program.cs` iz datoteke vjerodajnica (`Firebase:CredentialsPath`;
  datoteka `*firebase-adminsdk*.json` postoji samo na serveru).
- `INotificationService` (`NotificationService`): `SendToDevice`, `SendToMultipleDevices`
  (`SendEachForMulticastAsync`), `SendLocalized` (tekstovi iz `PushTexts` na jeziku uređaja –
  `DeviceToken.Language`), `SendToTopic`; postavlja `Notification`, `Apns` (i `Android` u
  `FcmService`).
- Uređaji se registriraju preko `POST api/fcm-tokens`; nevažeći tokeni se uklanjaju.
- Push se (osim chat poruka i podsjetnika) sprema i u `UserNotifications` – popis obavijesti u
  aplikaciji (`api/notifications`).
- Tipovi (`PushNotificationTypes`, polje `type` u data): `appointment_request`,
  `appointment_updated`, `appointment_reminder`, `body_measurement`, `client_goal`,
  `monthly_review`, `monthly_review_reminder`, `package_reminder`, `training`,
  `training_end_reminder`, `chat_message`.

### 6.4 Live Activities (iOS)

Live Activity treninga u tijeku (zaključani zaslon, Dynamic Island) prikazuje se na iPhoneu klijenta
i na svim iPhoneima trenera. Backend ga pokreće, ažurira i završava ActivityKit push porukama preko
FCM-a (`ApnsConfig.LiveActivityToken`), koristeći tokene iz `LiveActivityTokens` (`PushToStart` i
`Update`). Logika: `LiveActivityPushJob`, `Utilities/LiveActivityPush.cs`. Za treninge više klijenata
u istoj sesiji trener dobiva jednu aktivnost. Detalji: `docs/LIVE_ACTIVITY_PUSH.md`.

### 6.5 SignalR chat

- Hub `ChatHub` na `/api/hubs/chat`, `[Authorize]`; token u query parametru `access_token`.
- Klijenti samo slušaju; poruke se šalju REST-om, a server emitira događaje
  `MessageReceived`, `MessagesRead`, `ConversationUpdated` obama sudionicima.
- `SubClaimUserIdProvider`: SignalR user id = `sub` iz tokena, pa događaji stižu na sve uređaje
  korisnika.
- Druga strana dobiva i push (`chat_message`) bez sadržaja poruke.
- Sadržaj poruka i slika kriptira `ChatEncryptionService` (AES-GCM, ključ po `KeyId`): ključ iz
  `ChatEncryptionKey` (`c1`) ili, ako nije postavljen, ključ izveden HKDF-om iz `JWTSecretKey` (`j1`).
  Stari zapisi ostaju čitljivi preko svog `KeyId`.
- Prijava razgovora šalje e-mail administratoru (`ChatReports:Email`).

---

## 7. Integracije

| Integracija | Gdje u kodu | Namjena |
|---|---|---|
| **Stripe** – Apex Performance račun | `Features/Shop/*` (`ShopCheckout`, `ShopStripeWebhook`, `ShopOrderService`, `ShopOrderSyncJob`), `Features/Payments/CreatePayment.cs` | Checkout webshopa; webhook (`api/shop/stripe/webhook`) za završen/istekao checkout, povrate, sporove i rane fraud upozorenja, provjeren potpisom (`Stripe:ApexPerformance:WebhookSecret`); obrađeni eventi se pamte u `ShopStripeEvents` |
| **Stripe** – ReViv Plus račun | `Features/Payments`, `Features/Products/GetProductsFromStripe.cs`, `Features/ShippingProviders`, `Features/PriceLists`, `PriceListService` | Checkout ReViv Plus, čitanje proizvoda i cijena, webhook za promjene cijena (`product.updated`, `price.created`, `price.updated`) koji objavljuje novi cjenik |
| **BoxNow** | `Features/Shop/ShopOrderService.cs`, `Features/ShippingProviders/BoxNow`, `Utilities/BoxNow` | Dostava u paketomate: autorizacija (`/api/v1/auth-sessions`), kreiranje dostave (`/api/v1/delivery-requests`), PDF naljepnica (`/api/v1/parcels/{id}/label.pdf`). Postavke `BoxNow:ApexPerformance:*` i `BoxNow:ReVivPlus:*`; izvan produkcije shop koristi ReVivPlus postavke dok Apex nisu postavljene |
| **Firebase Cloud Messaging** | `NotificationService`, `FcmService`, `LiveActivityPushJob` | Push obavijesti (Android, iOS) i Live Activity push |
| **Apple Health / Health Connect** | `Features/ExternalActivities`, `Features/Trainings/SaveTrainingHeartRate.cs`, `Constants/HeartRateSources.cs`, `Constants/ExternalActivityTypes.cs` | Mobilne aplikacije šalju aktivnosti i sažetak pulsa (izvori `apple_health`, `health_connect`); API nema izravnu vezu s tim servisima |
| **Google Cloud Translate** | `Utilities/Localization/GoogleCloudConnector.cs`, `Features/Workouts/ImportWorkouts.cs` | Prijevod naziva/opisa pri uvozu vježbi (`GoogleCloudConfiguration:TranslateServiceUrl`) |
| **SMTP (MailKit)** | `EmailService` | Svi e-mailovi |
| **YouTube** | `Utilities/YoutubeHelper.cs` | Pomoć oko video linkova vježbi |

Napomena: eRačuni (fiskalizacija) čita plaćanja izravno iz Stripea; API ga ne poziva (vidi
`docs/SHOP_API.md`).

---

## 8. Konfiguracija

### 8.1 Datoteke i okruženja

- `appsettings.json`, `appsettings.Development.json`, `appsettings.Test.json` i
  `*firebase-adminsdk*.json` su u `.gitignore` i **postoje samo na serveru** (deploy ih ne
  prepisuje). Tajne se nikad ne commitaju – iz git povijesti su očišćene pri migraciji s Azure
  DevOpsa.
- U gitu je samo `appsettings.Production.json`, koji sadrži jedino sekciju `Rules`.
- `ASPNETCORE_ENVIRONMENT`: `Production` (produkcija), `Test` (test), `Development` (lokalno).
  O okruženju ovise: Swagger i developer exception page (samo `Development`/`Test`), zadano
  uključenje `ErrorAlertJob`-a, traženje pravila (`Rules:Published`) i posuđivanje ReVivPlus BoxNow
  postavki izvan produkcije.
- Connection string za migracije u CI-ju dolazi iz GitHub secreta `DB_CONNECTION_STRING`.

### 8.2 Ključevi konfiguracije koje kod koristi

Samo nazivi – vrijednosti su na serveru.

| Ključ | Namjena |
|---|---|
| `ConnectionStrings:DefaultConnection` | SQL Server baza (EF Core i Hangfire) |
| `JWTSecretKey` | Potpis JWT tokena; osnova za ključ Hangfire dashboard tokena i rezervni chat ključ |
| `ChatEncryptionKey` | Ključ za kriptiranje chata |
| `Firebase:CredentialsPath` | Putanja do Firebase service account datoteke |
| `WebAppUrl` | Osnovni URL web aplikacije za linkove u e-mailovima |
| `MailConfiguration:Host`, `Port`, `Username`, `Password`, `FromName`, `FromAddress` | SMTP |
| `Inquiries:Email` | Primatelj upita s landing stranice |
| `ChatReports:Email` | Primatelj prijava chata |
| `ErrorAlerts:Enabled`, `ErrorAlerts:Email` | Uključenje i primatelj alert e-mailova o greškama |
| `TrainingAlerts:Enabled`, `TrainingAlerts:Email` | Uključenje i primatelj večernjeg e-maila o sumnjivim treninzima (zadano `info@rdd.software`) |
| `Rules:Published` | Traže li se pravila suradnje na produkciji |
| `GoogleCloudConfiguration:TranslateServiceUrl` | Google Translate servis |
| `Stripe:ApexPerformance:SecretKey`, `WebhookSecret`, `SuccessUrl`, `CancelUrl` | Stripe Apex Performance |
| `Stripe:ReVivPlus:SecretKey`, `PriceWebhookSecret`, `TaxRateId`, `SuccessUrl`, `CancelUrl` | Stripe ReViv Plus |
| `BoxNow:ApexPerformance:{ApiUrl, ClientId, ClientSecret, WarehouseId, ContactNumber, ContactEmail, ContactName, PartnerId}` | BoxNow za webshop |
| `BoxNow:ReVivPlus:{ApiUrl, ClientId, ClientSecret, WarehouseId, ContactNumber, ContactEmail, ContactName, BoxNowLockerId}` | BoxNow za ReViv Plus |
| `Shop:Url`, `Shop:ShippingPrice`, `Shop:FreeShippingFrom`, `Shop:NotificationEmail` | Webshop (dio se može promijeniti i kroz `api/shop/admin/settings` / `ShopConfig`) |
| `PriceList:ReVivPlus:FileNamePrefix`, `AnchorDate`, `AlertEmail` | Dnevni cjenik |
| `PriceList:Trainings:FileNamePrefix` (zadano `CJENIK_USLUGA_APEX_PERFORMANCE_VISKOVO`), `AnchorDate` (zadano `10.9.2026.`, Pravilnik o isticanju bazne cijene NN 132/2026: usluge i roba osim hrane, pića, kozmetike i kućanskih proizvoda), `AlertEmail` (bez zadane vrijednosti) | Dnevni cjenik paketa treninga |
| `Serilog` sekcija | Logiranje (`ReadFrom.Configuration`) |

---

## 9. Deploy

### 9.1 Grane i tijek

| Grana | Workflow | Okruženje | Odobrenje |
|---|---|---|---|
| `test` | `.github/workflows/deploy-test.yml` ("Deploy to Test") | `test.apex-performance.fit` | Ne |
| `production` | `.github/workflows/deploy-production.yml` ("Deploy to Production") | `apex-performance.fit` | **Da** – GitHub Environment `production` s obaveznim reviewerom |

Pravilo projekta (`CLAUDE.md`): promjena se radi na `production` radnoj kopiji, prvo se commita i
pusha na `test`, provjeri na test API-ju, zatim se `test` spaja u `production` i pusha; produkcijski
deploy čeka ručno odobrenje vlasnika u GitHubu.

### 9.2 Koraci workflowa

Oba workflowa rade na **self-hosted** runneru (`runs-on: [self-hosted, apex-performance]`, Windows
server s IIS-om), s `concurrency` grupom bez prekidanja tekućeg deploya:

1. `actions/checkout@v4`, `actions/setup-dotnet@v4` (.NET 8.0.x).
2. `dotnet restore`, `dotnet build`, **`dotnet test`** (`tests/ApexPerformance.Tests`, `Release`;
   ako neki test padne, deploy staje prije publisha i migracija), `dotnet publish` u
   `publish_output` (konfiguracija `Test` na testu, `Release` na produkciji).
3. Instalacija `dotnet-ef` 8.0.8 ako ne postoji.
4. **`dotnet ef database update`** s `--context ApexPerformanceContext` i connection stringom iz
   secreta `DB_CONNECTION_STRING` – migracije se primjenjuju prije zamjene aplikacije.
5. Zaustavljanje IIS app poola (`ApexPerformanceTest` / `ApexPerformance`); čeka do 3 min, zatim
   gasi `w3wp.exe` tog poola.
6. `robocopy /MIR` u `C:\inetpub\wwwroot\apex-performance-test` / `…\apex-performance`, **bez**
   `appsettings.json`, `appsettings.Development.json`, `appsettings.Test.json`,
   `*firebase-adminsdk*.json`, `web.config` i foldera `Logs`, `wwwroot`, `ApexPerformanceCollection`.
7. Pokretanje app poola (do 1 min pokušaja).
8. Health check: test – `https://test.apex-performance.fit/swagger/v1/swagger.json`; produkcija –
   `https://apex-performance.fit/` (SPA fallback, jer je Swagger na produkciji isključen).

### 9.3 Server

Postavljanje novog servera (IIS siteovi i app poolovi, baze, Hangfire, runneri, datoteke koje postoje
samo na serveru) opisano je u **`docs/SERVER_SETUP.md`**.

---

## 10. Testovi

- Projekt `tests/ApexPerformance.Tests` (xUnit 2.9.2, `Microsoft.NET.Test.Sdk` 17.12.0,
  `coverlet.collector`), referencira `ApexPerformance.API`.
- Target framework je `net8.0`, kao API, pa je dovoljan .NET 8 SDK.
- API projekt ima `[assembly: InternalsVisibleTo("ApexPerformance.Tests")]`
  (`Properties/InternalsVisibleTo.cs`, jer je `GenerateAssemblyInfo` isključen), pa testovi vide i
  `internal` pravila (npr. `ShopPromo`, `ShopVisitPaths`, `ShopOrders`).
- Testovi pokrivaju čista pravila iz `Utilities/` i pomoćnih klasa, bez baze:

| Datoteka | Testira |
|---|---|
| `AppointmentReminderTests.cs` | `AppointmentReminder` – kada i s kojim tekstom ide podsjetnik |
| `ClientPackageTests.cs` | `ClientPackage` – odrađeni treninzi u mjesecu |
| `ExternalActivitiesTests.cs` | `ExternalActivityRules` |
| `LiveActivityPushTests.cs` | `LiveActivityPush` |
| `PackageReminderTests.cs` | `PackageReminder` |
| `PriceListCsvTests.cs` | `PriceListCsv` – format cjenika |
| `TrainingEndReminderTests.cs` | `TrainingEndReminder` |
| `TrainingHeartRateTests.cs` | Pravila pulsa treninga |
| `TrainingSessionsTests.cs` | `TrainingSessions` |
| `UserPicturesTests.cs` | `UserPictures` – linkovi slika profila |
| `WorkoutFavoritesTests.cs` | `WorkoutFavorites` |
| `WorkoutMusclesTests.cs` | `WorkoutMuscles` – pogađanje mišića iz naziva |
| `WorkoutSuggestionsTests.cs` | `WorkoutSuggestions` |
| `InquiryTests.cs` | `SendInquiryValidator` i `SendInquiryEndpoint` – studio dobiva upit, skriveno polje, 503 kad mail ne ode |
| `RegistrationTests.cs` | `RegisterUserValidator` – obavezna polja, e-mail, duljine |
| `PasswordChangeSessionsTests.cs` | Nova lozinka gasi ostale sesije (i webshop), trenutačna ostaje; link iz maila gasi sve; tuđe i završene sesije netaknute |
| `DeletedAccountTests.cs` | Obrisan korisnik, trener ili klijent ne može se prijaviti; tko ostaje (trener bez klijentskog profila, administrator, superadmin); gašenje sesija; SQL vidi i obrisane profile |
| `PasswordLinkTokenTests.cs` | Linkovi za lozinku: vrijede samo na `reset-password`, jednokratni, stari linkovi bez namjene; obične prijave nepromijenjene; `notifications/send` samo SA |
| `YoutubeHelperTests.cs` | `YoutubeHelper` – ID videa iz svih oblika YouTube linkova, sličica |
| `PushTextsTests.cs` | `PushTexts` – jezici, zamjenski hrvatski, nijedan tekst prazan |
| `EmailTemplatesTests.cs` | `Templates/*.html` – potpuni HTML, placeholderi koje kod puni, ništa u `<style>` |
| `PersonalRecordsTests.cs` | `PersonalRecordService.ParseReps` i `CalculateRecords` – ponavljanja iz teksta, najveća težina, procijenjeni 1RM (Epley), trajanje, udaljenost i tempo, novi rekord samo kad je stari nadmašen |
| `ChatEncryptionTests.cs` | `ChatEncryptionService` – AES-GCM šifriranje poruka, vezanost uz razgovor, izmijenjeni podaci, ključ `c1` / izvedeni `j1`, krivi ključ |
| `AccessSecurityTests.cs` | `HangfireDashboardAuthPolicy` (super admin, token u linku i kolačiću, API token ne otvara dashboard), `UserSessionTokenValidation` (tokeni bez uloga, neispravni `session_id` / `sub`), `User.HashPassword` |
| `RequestLogRedactionTests.cs` | `AdditionalRequestLogging.Redact` – lozinke, tokeni i tajne se ne logiraju (i u ugniježđenim objektima), skraćivanje na 4000 znakova |
| `ShopRulesTests.cs` | Webshop: `ShopSettings.ToSlug`, `VariantName`, `FormatPrice`; `ShopCheckoutValidator`, `ShopPromoCheckValidator`, `ShopContactValidator`; `PaymentValidations.IsOutsideEu` |
| `LoginProfilesTests.cs` | `LoginProfiles` – izbor profila samo za trenere, trener bez profila je trener, klijent bez izbora, token kao klijent samo s ulogom `Client`, vlastiti klijentski profil (nastaje jednom, veza na trenera, obrisan se vraća), `ProfileQueries.IsCoachLoggedInAsClient` |
| `ValidationAndDatesTests.cs` | `LoginRequestValidator`, `SendMessageValidator` (tekst ili podijeljena vježba, najviše 4000 znakova), `DateExtensions` |
| `RecordingProxy.cs` | Pomoćna klasa: lažna implementacija bilo kojeg sučelja (npr. `IEmailService`) bez mock paketa |
| `PasswordHashingTests.cs` | PBKDF2 hash sa solju (stane u stupac), prepoznavanje starog SHA-512 hasha i prelazak na novi pri prijavi, pogrešna lozinka ne mijenja hash, žig linka se mijenja s novim hashem; najmanje 8 znakova (`1003`) u `CreateUserValidator` i `ResetPasswordValidator` |
| `NutritionAccessTests.cs` | Dodavanje i uređivanje namirnica, mjernih jedinica i recepata samo za SA, Admin i Coach |
| `TrainingCreditsTests.cs` | Koji trening skida kredit (plan, trener kao klijent, bez kredita, naplaćen termin, već skinut taj dan) i hrvatski dan (ponoć UTC, promjena vremena) |
| `TrainingCreditConcurrencyTests.cs` | Na pravom SQL Serveru: trening skine 1 kredit i vrati koliko je ostalo; ništa na dan odobrenog ili pokrenutog termina (na čekanju, otkazan, odbijen i termin drugog dana ne smetaju); drugi trening istog dana ništa, sljedeći dan opet; bez kredita trening spremljen, kredit ne; online coaching, membership i trener kao klijent netaknuti; e-mail o niskom stanju jednom; brisanje vraća samo skinut kredit; dva spremanja odjednom skinu jedan kredit, dva brisanja odjednom vrate jedan (oba padaju bez zaključavanja). Bez `APEX_TEST_SQLSERVER` preskočeno |
| `DeleteAppointmentCreditsTests.cs` | Brisanje termina s dva klijenta: `Approved`/`InProgress` vraća po kredit točno tim klijentima, `Pending`/`Declined`/`Canceled` ne vraća ništa; u svim slučajevima obavijest (`AppointmentDeletedJob`) dobivaju točno ta dva klijenta, klijent drugog termina ništa; `GetClientsByAppointmentId` vraća klijente termina (InMemory, pravi `ClientService`) |
| `CancelationRequestCreditsTests.cs` | Odobrenje zahtjeva za otkazivanje vraća samo uzete kredite i ništa za već otkazan ili odbijen termin (InMemory) |
| `AppointmentConcurrencyTests.cs` | Na pravom SQL Serveru, svaka strana sa svojim DbContextom: isto odobrenje zahtjeva dvaput istovremeno, dva zahtjeva za otkazivanje istog termina, odobrenje zahtjeva i izravno otkazivanje – kredit vraćen točno jednom; pokretanje i otkazivanje te odobrenje i otkazivanje istovremeno, za oba redoslijeda spremanja (konačni status i krediti; nakon pokretanja i otkazivanja ponovno otkazivanje ne vraća kredit); odobreni zahtjev se ne može odbiti; neuspjela naplata kredita ne šalje e-mail o niskom stanju, a uspješna ga šalje jednom; pridruživanje odobreno dvaput istovremeno upiše klijenta jednom; odbijeni zahtjev za pridruživanje se ne odobrava; neuspjela naplata pri pridruživanju ne upisuje klijenta; dva termina istog klijenta odobrena istovremeno skinu oba kredita; zadnji kredit tražen dvaput istovremeno skine se jednom, drugo odobrenje dobije `1306`; odobrenje klijentu bez kredita se odbija; `DeclineExpiredRequestsJob` ne odbija termin ni zahtjev za otkazivanje odobren u međuvremenu; pad povrata kredita vraća zahtjev i termin kakvi su bili; audit log zapisan. Odbijanje termina (`decline`) nema vlastiti test utrke. Bez `APEX_TEST_SQLSERVER` preskočeno |
| `ShopInternalRulesTests.cs` | `ShopPromo` (`Normalize`, `UnitDiscount` postotak/iznos, zaokruživanje, kod za neke proizvode, `ClientUnitDiscount`), `ShopVisitPaths` (`Normalize`, `IsEvent`), `ShopOrders` (`DiscountLabel`, `ToResponse`) |

Pokretanje iz korijena repozitorija:

```bash
dotnet test tests/ApexPerformance.Tests/ApexPerformance.Tests.csproj
```

10. 12. 2026.: 370 testova, svi prolaze.

**Testovi na SQL Serveru** (`AppointmentConcurrencyTests`, atributi `[SqlServerFact]` i `[SqlServerTheory]`) rade samo kad varijabla
`APEX_TEST_SQLSERVER` sadrži connection string do SQL Servera namijenjenog testovima. Bez nje su prijavljeni kao
preskočeni (deploy runner je nema, pa ne pada i ne dira baze – ali ih tada ni ne provjerava; preskočen test nije
prolaz). Test sam stvara bazu `ApexRaceTest_<guid>`
(`EnsureCreated`), koja god da je baza u connection stringu, i na kraju je briše. Nikad ga ne usmjeravati na
server testne ili produkcijske baze aplikacije. Lokalno, npr. s jednokratnim kontejnerom:

```bash
docker run -d --name apex-race-sql -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=<jednokratna lozinka>" -p 14333:1433 mcr.microsoft.com/mssql/server:2022-latest
APEX_TEST_SQLSERVER="Server=localhost,14333;User Id=sa;Password=<jednokratna lozinka>;TrustServerCertificate=True" dotnet test tests/ApexPerformance.Tests/ApexPerformance.Tests.csproj --filter AppointmentConcurrencyTests
```

Deploy workflowi (test i produkcija) pokreću testove prije publisha; ako neki padne, deploy se ne
radi. Endpointi se testiraju bez servera preko `Factory.Create<T>(...)`
iz FastEndpointsa (ovisnosti se predaju konstruktoru, status odgovora je u `HttpContext.Response`).

---

## 11. Postojeća API dokumentacija

Dokumenti u `docs/` (na engleskom, za razvoj web i mobilnih aplikacija):

| Datoteka | Sadržaj |
|---|---|
| [`CHAT_API.md`](CHAT_API.md) | Chat trener ↔ klijent: pravila, REST endpointi, SignalR hub, slike i dijeljenje vježbi |
| [`LIVE_ACTIVITY_PUSH.md`](LIVE_ACTIVITY_PUSH.md) | Live Activity treninga na iPhoneu: tokeni, endpointi, push preko FCM-a |
| [`NOTIFICATIONS_API.md`](NOTIFICATIONS_API.md) | Popis obavijesti u aplikaciji i tipovi push poruka |
| [`RULES_API.md`](RULES_API.md) | Prihvaćanje pravila suradnje za individualne treninge |
| [`SERVER_SETUP.md`](SERVER_SETUP.md) | Postavljanje (ili obnova) Windows/IIS servera za API, test i webshop |
| [`SHOP_API.md`](SHOP_API.md) | Webshop: postavke, endpointi, Stripe, BoxNow |
| [`SUGGESTED_WORKOUTS_API.md`](SUGGESTED_WORKOUTS_API.md) | Predložene vježbe prema nazivu treninga |
| [`TRAININGS_API.md`](TRAININGS_API.md) | Treninzi: drop setovi i struktura setova |
| [`TRAINING_HEART_RATE_API.md`](TRAINING_HEART_RATE_API.md) | Start/kraj treninga i puls iz Apple Health / Health Connect |
| [`WORKOUT_CATEGORIES_API.md`](WORKOUT_CATEGORIES_API.md) | Kategorije vježbi i filtriranje |
| [`WORKOUT_MUSCLES_API.md`](WORKOUT_MUSCLES_API.md) | Mišići vježbi (primarni i sekundarni), kodovi |

---

### GET ne mijenja podatke

Radnje koje mijenjaju podatke idu POST-om: odobri/odbij/otkaži/započni termin
(`api/appointments/{approve|decline|cancel|progress}/{id}`), odobri/odbij zahtjev i pridruživanje
(`api/appointment-requests/{approve|decline|join}/{id}`), generiranje rasporeda
(`api/recurring-appointments/generate-next-week`), uključivanje/isključivanje ponavljajućeg termina,
termina trenera i proizvoda (`.../activity`), potvrda e-maila i `api/test`. Te rute su od 2026-12-11
do 2026-12-18 primale i GET za starije verzije aplikacija; sada primaju samo POST (GET više ne dolazi do endpointa nego ga hvata
fallback weba i vraća HTML stranicu, bez ikakve promjene podataka).
Test `ApiConventionTests` provjerava da nijedan endpoint koji mijenja podatke ne prima GET.

## 12. Poznata ograničenja i nalazi

Uočeno pri pisanju dokumentacije i testova (prosinac 2026.). Sve točke su riješene (1 i 2 9. 12. 2026., 3–8 10. 12. 2026.).

| # | Što | Gdje | Zašto je važno | Prijedlog |
|---|---|---|---|---|
| 1 | **Riješeno.** `POST /api/notifications/send` nije imao `Roles(...)` ni dozvolu: bilo koji prijavljeni korisnik (i klijent) mogao je poslati push s proizvoljnim naslovom i tekstom bilo kojem korisniku po `UserId` | `Features/Fcm/SendNotification.cs` | Zlouporaba (lažne obavijesti u ime studija) | Endpoint je sada samo za `UserRoles.SuperAdmin` (web, iOS i Android ga ne pozivaju; ostavljen za ručno slanje) |
| 2 | **Riješeno.** Tokeni bez uloga (link za postavljanje lozinke novim klijentima/trenerima 72 h, zaboravljena lozinka i registracija 10 min) bili su potpisani istim ključem kao prijava, a `UserSessionTokenValidation` ih je propuštao | `Extensions/PasswordLinkTokens.cs`, `Extensions/UserSessionTokenValidation.cs`, `AuthenticationService.GenerateSetPasswordToken`, `ForgotPassword.cs`, `RegisterUser.cs` | Takav token radio je na svakom endpointu bez `Roles(...)` i nakon što je lozinka postavljena | Token ima `purpose=set-password` i žig trenutne lozinke: vrijedi samo na `POST api/users/reset-password` i samo do promjene lozinke (vidi 2.3). Stari linkovi bez namjene vrijede samo na `reset-password` dok ne isteknu (najviše 72 h) |
| 3 | **Riješeno.** Lozinke su se spremale kao SHA-512 bez soli | `Database/Entities/User.cs` (`HashPassword`) | Brz hash bez soli je lako probiti ako baza procuri; iste lozinke imaju isti hash | `PasswordHasher<User>` (PBKDF2); stari hash i dalje vrijedi, a pri prvoj uspješnoj prijavi (app ili shop) zamijeni se novim (vidi 2.3) |
| 4 | **Riješeno.** Nije bilo pravila za jačinu lozinke (samo `NotEmpty`) | `ResetPasswordValidator` (`Features/Users/ResetUserPassword.cs`), `CreateUser.cs`, `ShopAccount.cs` | Dopuštene su lozinke od jednog znaka | Najmanje 8 znakova u `CreateUser` i `reset-password` (postavljanje i promjena lozinke), kod `1003`; prijava (i u shopu, koji nema registraciju) prima stare lozinke. Tekst koda je u webu, mobilne aplikacije ga trebaju dodati |
| 5 | **Riješeno.** Dodavanje i uređivanje namirnica, mjernih jedinica i recepata bilo je dopušteno svakom prijavljenom korisniku, i klijentu | `Features/Ingredients/CreateIngredient.cs`, `UpdateIngredient.cs`, `Features/MeasurementUnits/Create…`/`Update…`, `Features/Recipes/CreateRecipe.cs`, `UpdateRecipe.cs` | Brisanje je samo za SA, pa je pristup za izmjene vjerojatno nenamjerno širok | `Roles(SuperAdmin, Administrator, Coach)` na POST/PUT; čitanje ostaje za sve prijavljene (web, iOS i Android ove endpointe ne pozivaju) |
| 6 | **Riješeno.** Testni projekt je ciljao `net9.0`, API `net8.0`; deploy workflowi nisu pokretali testove | `tests/ApexPerformance.Tests/ApexPerformance.Tests.csproj`, `.github/workflows/deploy-*.yml` | Testovi se ne vrte automatski; za lokalno pokretanje treba drugi SDK | Testni projekt je na `net8.0`; korak `dotnet test` prije publisha u oba deploy workflowa (vidi 9.2) |
| 7 | **Riješeno.** Dio poslovnih pravila webshopa je `internal` (`ShopPromo` – popusti promo kodova, `ShopVisitPaths`, `ShopOrders`) | `Features/Shop/ShopPromo.cs`, `ShopVisits.cs`, `ShopCheckout.cs` | Testni projekt ih ne vidi pa izračun popusta nije pokriven testovima | `Properties/InternalsVisibleTo.cs`; testovi u `ShopInternalRulesTests.cs` |
| 8 | **Riješeno.** `UnitTest1.cs` je bio prazan predložak | `tests/ApexPerformance.Tests/UnitTest1.cs` | Brojao se kao test koji ništa ne provjerava | Obrisan |
