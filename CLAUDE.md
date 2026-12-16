# apex-performance-api

ASP.NET (.NET 8) backend for the Apex Performance fitness-coaching app.
Production API: https://apex-performance.fit/api — Test API: https://test.apex-performance.fit/api

## Branches

- `production` — the working branch. Make changes here.
- `test` — deploys to the test API via the "Deploy to Test" GitHub Action, no approval needed.
- Pushing to `production` triggers "Deploy to Production". The `production` GitHub Environment only
  limits which branch may deploy; it has no required reviewer, so the deploy starts right after the push.
  This deploy also applies EF Core migrations, so treat it as carefully as a real production release.

## Required workflow for any change

Never push straight to `production` without going through `test` first:

1. Before starting any work, `git checkout production && git pull origin production --ff-only` so the change is
   made on the latest code (no need for the user to ask). Then make the change on `production` (the working tree).
2. `git stash push -u` the changed files (or just the ones relevant to this change).
3. `git checkout test && git pull origin test --ff-only`
4. `git stash pop`
5. Commit, then `git push origin test`.
6. Wait for the "Deploy to Test" GitHub Action to finish (`gh run list --branch test`, poll with `gh run view <id>`).
7. Verify the change against the test API before going further — hit the real endpoint (or the frontend
   pointed at it) and confirm the change is actually live; do not fabricate verification.
8. `git checkout production && git pull origin production --ff-only && git merge test --no-edit`
9. `git push origin production`. The repo owner has given standing permission to push to `production`
   without asking first, once steps 1–7 are done (the change went through `test`, deployed and was
   verified there). If the push is still denied by a permission check, say so and stop; don't work
   around it.
10. Wait for the "Deploy to Production" GitHub Action (`gh run list --branch production`, then
    `gh run view <id> --json status,conclusion`). If the run is `waiting`, a required reviewer has been
    added to the `production` Environment since: tell the user it waits for their approval in GitHub,
    and don't take their word that they approved it; check the run's status again.
11. Once the run is `completed`/`success`, verify the live change against the production API.

Push every change as soon as it is done: run the steps above for each change right away, all the way to
production, without asking. Don't leave a change only in the local checkout and don't hold it back to batch with
later work. A change that doesn't build or fails tests isn't done: fix it first, never push it just to have pushed.

## Branches cleanup

Always delete branches that are already merged into `production` or no longer needed, locally and on GitHub,
without being asked (after merging work, delete its branch). Never delete `production` or `test`. A merged branch
(`git branch -r --merged origin/production`) is safe to delete; an unmerged one only when it is clearly obsolete
(its change was superseded or made pointless) — if unsure, or it may still be in use by another session, ask
first. Report which branches were deleted.

## Known gotchas

- Migrations run automatically as part of "Deploy to Production" — a schema change merged to `production`
  is not just a code deploy, it will alter the live database as soon as the deploy runs. Double-check migrations are
  correct and reversible before pushing.
- appsettings/Firebase key files were purged from git history entirely during the Azure DevOps → GitHub
  migration — never reintroduce real secrets into tracked files; use the deployment environment's own
  secret store.
- `bin/` and `obj/` under `src/ApexPerformance.API/` and `tests/ApexPerformance.Tests/` are build output —
  don't commit them (they should already be untracked/ignored; verify with `git status` before committing).

## Documentation

Keep the docs in step with the code: update them in the same commit as the change, not later.

- `docs/TEHNICKA_DOKUMENTACIJA.md` — the endpoint table (route and who may call it), entities and migrations,
  configuration keys, background jobs, and anything else a developer needs to know about the change.
- The topic docs (`docs/*_API.md`, e.g. `SHOP_API.md`, `TRAININGS_API.md`) when the change touches their area —
  the web and mobile apps are built from them.
- A change users can see (a new or changed screen, flow, rule or right) also needs the user manual in the web
  repo, `apex-performance-web/docs/KORISNICKI_PRIRUCNIK.md`. If this session doesn't update it, tell the user it
  still needs that chapter.
- If a change needs no doc update, say so when you report it instead of leaving it out silently.

## Status projekta (STATUS.md)

`STATUS.md` u korijenu repozitorija je kratki pregled stanja projekta. Iz njega se puni vlasnikov dashboard svih projekata.

- Na kraju svake sesije u kojoj si nešto promijenio ažuriraj `STATUS.md` i stavi ga u isti commit ili PR kao i samu promjenu.
- Ažuriraj: **Verzija**, **Zadnje ažurirano** (današnji datum), **Zadnje isporučeno** (najnovije gore, s datumom, najviše 6 stavki, starije briši) i **Čeka** (što je otvoreno i na kome: na tebi, na klijentu, na App Storeu ili Google Playu…).
- **Status** je jedno od: Aktivan, Čeka, Miruje, Gotov.
- **Klijent** mijenjaj samo kad znaš da se promijenio dogovor ili komunikacija. Ne izmišljaj; ako nešto ne znaš, ostavi kako je.
- Piši kratko i na hrvatskom, jedna stavka u jednom retku. Bez tajni, ključeva, lozinki i osobnih podataka (osim imena kontakt osobe).
