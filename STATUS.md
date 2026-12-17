# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (17. 12. 2026.)
- **Zadnje ažurirano:** 2026-12-17

## Zadnje isporučeno
- 2026-12-17 Klijent s individualnim treninzima bez kredita i bez nadolazećeg odobrenog termina: current-client vraća isLocked (aplikacije zaključaju sve osim profila)
- 2026-12-16 Ponovno slanje pristupnih podataka (novi link za lozinku) klijentu ili treneru: POST api/clients/{id}/send-credentials i api/coaches/{id}/send-credentials
- 2026-12-16 CLAUDE.md: svaka izmjena odmah ide na test pa na produkciju, bez skupljanja
- 2026-12-15 Počišćeni branchevi (36 mergana ili zastarjela obrisana); CLAUDE.md: mergani i nepotrebni branchevi se uvijek brišu
- 2026-12-15 Uklonjen stari POST api/products (slike u mapu Uploads); nijedna aplikacija ga nije koristila
- 2026-12-15 Brisanje noćnih backupa na Google Driveu starijih od 7 dana (uvijek ostaje 7 najnovijih) ugrađuje se u apex-backup.ps1 na serveru; upute i kod u SERVER_SETUP.md

## Čeka
- Brisanje starih backupa: blok je u apex-backup.ps1 i dry-run je prošao (38 mapa za brisanje); uključiti s $DriveDryRun = $false (na vlasniku).
- Prijava trenera kao klijenta: API i web su na produkciji; iOS i Android u sljedećim izdanjima.
- Zaključavanje klijenta bez kredita: web odmah, iOS i Android u sljedećim izdanjima (do tada stare verzije aplikacija nisu zaključane).
- Pravila privatnosti (treninzi s drugih uređaja) objavljuju se zajedno s backendom i aplikacijama (na vlasniku).

## Klijent
- Aplikacija je u stvarnoj upotrebi (termini, krediti i prijave klijenata).
- Zadaci i zahtjevi vode se u Todoistu, sekcija Apex Performance.
