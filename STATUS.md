# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (18. 12. 2026.)
- **Zadnje ažurirano:** 2026-12-18

## Zadnje isporučeno
- 2026-12-18 Webshop: bazna cijena po proizvodu i dnevni cjenik (CSV u 7:30 i pri promjeni cijene, arhiva 30 dana, javno preuzimanje)
- 2026-12-18 Ugašen GET na 13 adresa koje mijenjaju podatke (odobri/odbij/otkaži termin, zahtjevi, raspored, activity, potvrda e-maila); primaju samo POST
- 2026-12-17 Klijent s individualnim treninzima bez kredita i bez nadolazećeg odobrenog termina: current-client vraća isLocked (aplikacije zaključaju sve osim profila)
- 2026-12-16 Ponovno slanje pristupnih podataka (novi link za lozinku) klijentu ili treneru: POST api/clients/{id}/send-credentials i api/coaches/{id}/send-credentials
- 2026-12-16 CLAUDE.md: svaka izmjena odmah ide na test pa na produkciju, bez skupljanja
- 2026-12-15 Počišćeni branchevi (36 mergana ili zastarjela obrisana); CLAUDE.md: mergani i nepotrebni branchevi se uvijek brišu

## Čeka
- Cjenik webshopa: potvrditi datum bazne cijene (zadano 2.5.2025.), oznaku u nazivu datoteke (W1_01) i e-mail za upozorenja; upisati bazne cijene i šifre proizvoda (na vlasniku).
- Brisanje starih backupa: blok je u apex-backup.ps1 i dry-run je prošao (38 mapa za brisanje); uključiti s $DriveDryRun = $false (na vlasniku).
- Prijava trenera kao klijenta: API i web na produkciji; Android 1.52 na testiranju, iOS 1.24 u TestFlightu (slanje na pregled na vlasniku).
- Zaključavanje klijenta bez kredita: web i iOS 1.23 na produkciji; Android 1.51+ samo na testiranju na Google Playu.
- Pravila privatnosti (treninzi s drugih uređaja) objavljuju se zajedno s backendom i aplikacijama (na vlasniku).

## Klijent
- Aplikacija je u stvarnoj upotrebi (termini, krediti i prijave klijenata).
- Zadaci i zahtjevi vode se u Todoistu, sekcija Apex Performance.
