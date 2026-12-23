# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (23. 12. 2026.)
- **Zadnje ažurirano:** 2026-12-23

## Zadnje isporučeno
- 2026-12-23 Live Activity: trening pokrenut pa obrisan prije nego što se iPhone javio više ne ostaje na zaključanom zaslonu klijenta
- 2026-12-23 Potpis na treningu: API sprema tko je trening pokrenuo, završio i označio odrađenim i vraća ga u popisu treninga (klijent vidi samo ime trenera, ostale kao „Studio”); migracija Training signature
- 2026-12-23 Treninge iz aplikacija pokreće i završava i sesiju sprema samo trener tog klijenta (ne admin ni superadmin); push za novi trening samo kad je izričito tražen; Generiraj raspored preskače samo klijenta bez kredita, ne cijeli termin
- 2026-12-23 Lažni treninzi od 21. 12. obrisani na webu (vlasnik)
- 2026-12-23 Demo računi (korisničko ime sadrži „demo”) odvojeni od stvarnih: treneri i administratori ne vide ni ne biraju demo klijente, demo trener vidi samo demo klijente; samo SuperAdmin vidi sve
- 2026-12-23 Obrisani korisnici, treneri i klijenti više se ne mogu prijaviti, a njihove prijave se gase; superadmin ne može obrisati sam sebe

## Čeka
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
