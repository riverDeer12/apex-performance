# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (17fd4fe)
- **Zadnje ažurirano:** 2026-12-15

## Zadnje isporučeno
- 2026-12-15 Počišćeni branchevi (36 mergana ili zastarjela obrisana); CLAUDE.md: mergani i nepotrebni branchevi se uvijek brišu
- 2026-12-15 Uklonjen stari POST api/products (slike u mapu Uploads); nijedna aplikacija ga nije koristila
- 2026-12-15 Brisanje noćnih backupa na Google Driveu starijih od 7 dana (uvijek ostaje 7 najnovijih) ugrađuje se u apex-backup.ps1 na serveru; upute i kod u SERVER_SETUP.md
- 2026-12-14 GET api/time-slots/all vraća status (aktivno dok termin nudi barem jedan trener)
- 2026-12-14 Trener se može prijaviti kao klijent (vlastiti klijentski profil za svoje treninge i treninge s drugih uređaja); čeka build, test i deploy
- 2026-12-13 CLAUDE.md: dokumentacija i STATUS.md ažuriraju se u istom commitu kao promjena

## Čeka
- Brisanje starih backupa: blok je u apex-backup.ps1 i dry-run je prošao (38 mapa za brisanje); uključiti s $DriveDryRun = $false (na vlasniku).
- Prijava trenera kao klijenta: build, testovi i deploy na test pa production (na vlasniku); web izbor profila pri prijavi, iOS i Android u sljedećim izdanjima.
- Pravila privatnosti (treninzi s drugih uređaja) objavljuju se zajedno s backendom i aplikacijama (na vlasniku).

## Klijent
- Aplikacija je u stvarnoj upotrebi (termini, krediti i prijave klijenata).
- Zadaci i zahtjevi vode se u Todoistu, sekcija Apex Performance.
