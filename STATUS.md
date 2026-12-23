# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (23. 12. 2026.)
- **Zadnje ažurirano:** 2026-12-23

## Zadnje isporučeno
- 2026-12-23 Demo računi (korisničko ime sadrži „demo”) odvojeni od stvarnih: treneri i administratori ne vide ni ne biraju demo klijente, demo trener vidi samo demo klijente; samo SuperAdmin vidi sve
- 2026-12-23 Obrisani korisnici, treneri i klijenti više se ne mogu prijaviti, a njihove prijave se gase; superadmin ne može obrisati sam sebe
- 2026-12-23 Promjena lozinke odjavljuje sve ostale prijave tog korisnika (aplikacije, web i webshop)
- 2026-12-23 Večernji e-mail (22:30) i GET api/training-alerts: sumnjivi treninzi dana (dva treninga isti dan, završen u sesiji bez vremena, nije spremio trener, kasno dodan u sesiju)
- 2026-12-21 Trener prijavljen kao klijent: uvoz vlastitih treninga iz Excela/CSV-a (Numbers izvozom) i Excel predložak; vidi i svoje planirane treninge; api/profile vraća isCoachInClientProfile
- 2026-12-18 Datum bazne cijene treninga 10.9.2026. (NN 132/2026, usluge); cjenik se ponovno objavljuje i pri promjeni bazne cijene ili datuma

## Čeka
- Lažni treninzi 21. 12. (dva klijenta, sesija spremljena s računa superadmin): obrisati na webu; planirani trening iz 15:54 tek uz potvrdu trenera (na vlasniku).
- Superadmin se ne koristi u aplikacijama na telefonu: lozinka promijenjena 23. 12.; trenerima osobni računi (na vlasniku).
- Google Play: novi podaci za prijavu recenzenata (demo trener i klijent umjesto superadmina) na pregledu kod Googlea.
- Cjenik treninga: e-mail za upozorenja (PriceList:Trainings:AlertEmail) na serveru (na vlasniku).
- Brisanje starih backupa: blok je u apex-backup.ps1 i dry-run je prošao (38 mapa za brisanje); uključiti s $DriveDryRun = $false (na vlasniku).
- Prijava trenera kao klijenta: API i web na produkciji; Android 1.52 na testiranju, iOS 1.24 u TestFlightu (slanje na pregled na vlasniku).
- Zaključavanje klijenta bez kredita: web i iOS 1.23 na produkciji; Android 1.51+ samo na testiranju na Google Playu.
- Pravila privatnosti (treninzi s drugih uređaja) objavljuju se zajedno s backendom i aplikacijama (na vlasniku).

## Klijent
- Aplikacija je u stvarnoj upotrebi (termini, krediti i prijave klijenata).
- Zadaci i zahtjevi vode se u Todoistu, sekcija Apex Performance.
