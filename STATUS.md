# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (23. 12. 2026.)
- **Zadnje ažurirano:** 2026-12-28

## Zadnje isporučeno
- 2026-12-29 Termini: otkazivanje, odbijanje, odobravanje, pokretanje, odgovor na zahtjev za otkazivanje i posao isteklih zahtjeva rade pod zaključavanjem termina u jednoj transakciji, obavijest o niskom stanju kredita tek nakon commita; utrke provjerene na lokalnom SQL Serveru
- 2026-12-28 Bruno kolekcija: prijavni podaci i tokeni su tajne varijable okruženja
- 2026-12-25 Podsjetnik i Live Activity sesije: „Završi sesiju (N)” (iOS 1.27+ dobiva kategoriju sesije, starije verzije ostaju kao prije)
- 2026-12-23 Pregled prije generiranja rasporeda (GET next-week/preview); generiranje više ne radi termine iz neaktivnih ponavljajućih termina
- 2026-12-23 Live Activity: trening pokrenut pa obrisan prije nego što se iPhone javio više ne ostaje na zaključanom zaslonu klijenta
- 2026-12-23 Potpis na treningu: API sprema tko je trening pokrenuo, završio i označio odrađenim i vraća ga u popisu treninga (klijent vidi samo ime trenera, ostale kao „Studio”); migracija Training signature

## Čeka
- Zaključavanje termina: čeka pregled vlasnika, zatim test; na produkciju tek uz izričito odobrenje vlasnika. Nije provjereno na test API-ju ni na deploy runneru (SQL testovi se tamo preskaču).
- Popisano, nije popravljeno: pridruživanje (JoinRequest) i DeclineExpiredRequestsJob bez zaključavanja; e-mail i push o niskom stanju kredita šalju se prije commita; krediti istog klijenta preko različitih termina mogu se pregaziti i otići u minus.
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
