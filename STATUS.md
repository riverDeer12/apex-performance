# Status projekta

> Ovu datoteku ažurira Claude Code na kraju svake sesije (pravila su u `CLAUDE.md`). Iz nje se puni dashboard svih projekata.

- **Projekt:** Apex Performance – API (backend)
- **Klijent:** Apex Performance (fitness studio)
- **Status:** Aktivan
- **Verzija:** production = test (77f678d)
- **Zadnje ažurirano:** 2026-12-14

## Zadnje isporučeno
- 2026-12-14 Trener se može prijaviti kao klijent (vlastiti klijentski profil za svoje treninge i treninge s drugih uređaja); čeka build, test i deploy
- 2026-12-13 CLAUDE.md: dokumentacija i STATUS.md ažuriraju se u istom commitu kao promjena
- 2026-12-11 Pro forma računi za Private/Online Coaching i Membership proizvode (nova migracija: računi i membership proizvodi)
- 2026-12-11 Sigurnost: klijenti, status termina, mjere i FMS samo za osoblje (treneri za svoje klijente); zahtjeve za pridruživanje odobrava samo osoblje; klijent rezervira samo za sebe i slobodan termin
- 2026-12-11 Prijava s weba u HttpOnly kolačiću; radnje koje mijenjaju podatke idu POST-om (GET ostaje za stare verzije aplikacija)
- 2026-12-11 Odobreno otkazivanje vraća samo uzete kredite i samo jednom; ReViv Plus: BoxNow paket samo za plaćenu narudžbu i samo jednom

## Čeka
- Prijava trenera kao klijenta: build, testovi i deploy na test pa production (na vlasniku); web izbor profila pri prijavi, iOS i Android u sljedećim izdanjima.
- Pravila privatnosti (treninzi s drugih uređaja) objavljuju se zajedno s backendom i aplikacijama (na vlasniku).

## Klijent
- Aplikacija je u stvarnoj upotrebi (termini, krediti i prijave klijenata).
- Zadaci i zahtjevi vode se u Todoistu, sekcija Apex Performance.
