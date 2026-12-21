# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (21. 12. 2026.)
- **Zadnje ažurirano:** 2026-12-21

## Zadnje isporučeno
- 2026-12-21 Trener prijavljen kao klijent: uvoz vlastitih treninga iz Excela/CSV-a (Numbers izvozom) i Excel predložak; vidi i svoje planirane treninge; api/profile vraća isCoachInClientProfile
- 2026-12-18 Datum bazne cijene treninga 10.9.2026. (NN 132/2026, usluge); cjenik se ponovno objavljuje i pri promjeni bazne cijene ili datuma
- 2026-12-18 Bazne cijene i dnevni cjenik (CSV, arhiva 30 dana) za pakete treninga; isti dan dodan pa uklonjen cjenik webshopa
- 2026-12-18 Ugašen GET na 13 adresa koje mijenjaju podatke (odobri/odbij/otkaži termin, zahtjevi, raspored, activity, potvrda e-maila); primaju samo POST
- 2026-12-17 Klijent s individualnim treninzima bez kredita i bez nadolazećeg odobrenog termina: current-client vraća isLocked (aplikacije zaključaju sve osim profila)
- 2026-12-16 Ponovno slanje pristupnih podataka (novi link za lozinku) klijentu ili treneru: POST api/clients/{id}/send-credentials i api/coaches/{id}/send-credentials

## Čeka
- Cjenik treninga: e-mail za upozorenja (PriceList:Trainings:AlertEmail) na serveru (na vlasniku).
- Brisanje starih backupa: blok je u apex-backup.ps1 i dry-run je prošao (38 mapa za brisanje); uključiti s $DriveDryRun = $false (na vlasniku).
- Prijava trenera kao klijenta: API i web na produkciji; Android 1.52 na testiranju, iOS 1.24 u TestFlightu (slanje na pregled na vlasniku).
- Zaključavanje klijenta bez kredita: web i iOS 1.23 na produkciji; Android 1.51+ samo na testiranju na Google Playu.
- Pravila privatnosti (treninzi s drugih uređaja) objavljuju se zajedno s backendom i aplikacijama (na vlasniku).

## Klijent
- Aplikacija je u stvarnoj upotrebi (termini, krediti i prijave klijenata).
- Zadaci i zahtjevi vode se u Todoistu, sekcija Apex Performance.
