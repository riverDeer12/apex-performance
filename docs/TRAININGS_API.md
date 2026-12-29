# Trainings API: drop sets

Sets of a training exercise (in `GET /trainings`, `POST /trainings`, `PUT /trainings/{id}` and the same for
training templates) have `isDropSet`:

```json
"sets": [
  { "reps": "10", "weight": 80, "isDropSet": false },
  { "reps": "8", "weight": 60, "isDropSet": true },
  { "reps": "6", "weight": 40, "isDropSet": true }
]
```

A drop set is done right after the previous set without rest: the same exercise with other reps and less
weight. The sets above are one set of 10 × 80 kg with two drops. `isDropSet` is optional in requests
(`false` by default) and ignored on the first set of an exercise. Apps show drops indented under their set and
don't count them as separate sets.

## Exercise in a training

Each exercise has `workoutId`, so tapping it in a training opens that workout with its description, video and
muscles: `GET /workouts/{id}` returns one workout (same as an item of `GET /workouts`). Clients get the workouts
their plan includes and also the ones in their own trainings; others give `404`.

## Duration of a set

Every set can have `durationSeconds` (optional, 1–86400): how long the set lasted, for any exercise. The apps
show a duration input (min:s) next to repetitions and weight on every set, none of them required, and show the
duration in the training (e.g. `8 × 60 kg · 0:45`, `1:30`, or `1:30 · 10 kg`). Whether a workout is "timed"
no longer matters: `isTimed` is still returned and accepted for older apps, the current apps ignore it.

```json
"sets": [
  { "reps": null, "weight": null, "isDropSet": false, "durationSeconds": 60 },
  { "reps": null, "weight": 10, "isDropSet": false, "durationSeconds": 45 }
]
```

## Personal records of held sets

`GET /personal-records` also returns records of type `LongestDuration` for sets held for a time without
repetitions (e.g. a plank): `value` is the longest such set in seconds (show it as min:s), `weight` the weight of
that set (0 without weight). These held sets don't count for `MaxWeight` and `EstimatedOneRepMax`; sets with
repetitions count for them whether or not they have a duration.

## Credits: a saved training takes one (since 29.12.2026)

A training the staff saves for a client with individual trainings (`PrivateCoaching`) takes one of the client's
credits, so the coach no longer lowers the credits by hand after entering it. `POST /trainings` answers with
`credit` (other training answers have `credit: null`):

```json
"credit": { "outcome": "Taken", "creditsLeft": 4 }
```

| `outcome` | Meaning | App shows (after saving) |
|---|---|---|
| `Taken` | One credit taken | "Klijentu je skinut 1 kredit (ostalo: 4)." |
| `AppointmentCharged` | The client had an approved or started appointment that day: its credit was taken when it was approved | "Kredit nije skinut: klijent je danas imao odobren termin." |
| `AlreadyTakenToday` | Another training that day already took a credit (at most one a day, Croatian time) | "Kredit nije skinut: danas je već skinut za drugi trening." |
| `NoCredits` | The client has no credits: the training is saved, no credit taken (credits never go below zero) | warning: "Klijent nema kredita: trening je spremljen, kredit nije skinut." |
| `NotUsed` | Online coaching, membership or a coach's own client profile; `creditsLeft` is null | nothing |

- A session saves one training per client: show one message for the session, e.g. "Skinut kredit: Ana (ostalo 4),
  Marko (ostalo 0)" and a warning for clients with `NoCredits`.
- Trainings saved in the background (the apps' auto-save) also take the credit; deleting a training gives its credit
  back. `DELETE /trainings/{id}` answers `{ "id": "…", "creditReturned": true }`; the apps may say "Klijentu je
  vraćen 1 kredit.".
- Import of a coach's own trainings and trainings from other devices (Apple Health, Health Connect) take nothing.
- Approving an appointment doesn't look at trainings: an appointment approved after a training of the same day is
  charged separately. Changing a training's date doesn't change credits.

## Sessions: clients training at the same time

The apps' session form makes one training per client, all with one time. They share `sessionId` (a Guid the app
generates once per session):

- `POST /trainings` and `PUT /trainings/{id}` accept an optional `sessionId`. On `PUT`, a missing or null
  `sessionId` keeps the training's session (older apps), `"00000000-0000-0000-0000-000000000000"` takes the
  training out of its session.
- Training responses have `sessionId` (null for a training on its own).
- Only the client's own coach (a `CoachClient` of the logged in user, whatever its other roles) saves a training
  with a new `sessionId` (`POST`, or `PUT` that puts it into a session) and changes `PUT /trainings/{id}/times`.
  Anyone else, administrators and the superadmin included, gets `400` with code `1101`. Administrators correct a
  training on the web with `PUT /trainings/{id}/completion`. Since 23.12.2026, after a session of two clients was
  saved from the superadmin account on 21.12.2026.
- Trainings in `GET /trainings` and `GET /trainings/{id}/session` have `signature`: who created, started, ended and
  completed them, each `{ "name": "Ivan Horvat" | null, "role": "Coach" | "Administrator" | "Client" | "Staff" }` or
  null (not done yet, or done before 23.12.2026, when the signature was added). Clients see names of coaches and
  clients only; for administrators and other staff (`Staff`, e.g. the superadmin) `name` is null and the apps show
  "Studio". Other training answers (create, update, times) have `signature: null`.
- `POST /trainings` sends the client a push only with `"notifyClient": true` (since 23.12.2026; before, unless
  false). The apps and the web always send the field.
- `GET /trainings/{id}/session`: the trainings of its session that the user may see, the training itself
  included, oldest first. Trainings saved before `sessionId` are grouped by the same creator and the same start to
  the second (`TrainingSessions.SameSession`, unit tested). A training on its own returns only itself; `404` when
  the training isn't visible.
- The end reminder of a session (docs/LIVE_ACTIVITY_PUSH.md) groups by `sessionId` when there is one.

## Suspicious trainings (administrators)

`GET /training-alerts?day=YYYY-MM-DD` (SuperAdmin, Administrator; `day` in Croatian time, today when left out) lists
the trainings of that day that may have been saved by mistake. The same list is emailed every evening at 22:30.
Nothing is changed; a person decides and deletes a wrong training with `DELETE /trainings/{id}`.

```json
{ "day": "2026-12-21", "trainings": [ { "id": "…", "clientId": "…", "client": "Ana Horvat",
  "name": "Lower Body", "sessionId": "…", "date": "…", "startedAt": null, "endedAt": null, "isCompleted": true,
  "createdAt": "…", "createdBy": "superadmin",
  "reasons": ["completed-in-session-without-times", "not-saved-by-coach"],
  "reasonTexts": ["u sesiji, a označen završenim bez početka i kraja", "nije ga spremio klijentov trener"] } ] }
```

Reasons: `two-trainings-one-day`, `completed-in-session-without-times`, `not-saved-by-coach` (neither a coach of the
client nor the client), `added-late-to-session` (saved more than 10 minutes after the session started, with its start).

## Import of a coach's own trainings (Excel, CSV, Numbers)

For a coach logged in with their own client profile (the token has only the `Client` role and the user is a
coach). Anyone else gets `403`.

- `GET /trainings/import/template`: Excel file `Apex_predlozak_treninzi.xlsx` with sheets `Treninzi`
  (header and example rows), `Upute` and `Vježbe` (Croatian names of all exercises, to copy).
- `POST /trainings/import`, multipart with `file` (`.xlsx` or `.csv`, at most 5 MB and 5000 rows). Numbers
  can't be read: the app tells the user to export from Numbers (Share → Export → Excel or CSV).
  Answers right away:

```json
{
  "createdTrainingsCount": 12,
  "skippedTrainingsCount": 1,
  "issues": [
    { "rowNumber": 7, "training": "Snaga – noge", "exercise": "Mrtvo dizanje",
      "reason": "Vježba ne postoji u katalogu vježbi; dodajte je ili ispravite naziv." }
  ]
}
```

  `400` with code `1001` and a Croatian message when the file can't be read or a required column is missing
  (e.g. `"1001 Nedostaju stupci: Trening."`), `1000` when the file is empty.

File format: the first sheet (or the CSV) has a header row; columns are found by name, in any order, Croatian or
English, letter case, diacritics and a unit in brackets don't matter:

| Column | Also | Required | Value |
|---|---|---|---|
| Datum | Date | yes | `21.12.2026.`, `2026-12-21`, `21/12/2026` or an Excel date |
| Vrijeme | Time | no | `18:30` or an Excel time; without it the training is at 12:00 |
| Trening | Training | yes | training name, at most 200 characters |
| Vježba | Exercise | yes | exercise name as in the catalog, in any language |
| Ponavljanja | Reps | no | text, e.g. `8` or `8-10` |
| Težina (kg) | Weight | no | kilograms, decimal comma or point |
| Trajanje | Duration | no | seconds (`90`), `min:s` (`1:30`) or `h:min:s` |
| Udaljenost (km) | Distance | no | kilometres, saved as metres |
| Napomena | Note | no | the exercise's note (first one of its rows) |

Rules (`TrainingImportPlan`, unit tested):

- One row is one set. Rows with the same date, time and training name are one training; consecutive rows with the
  same exercise are its sets. A row with no reps, weight, duration or distance only adds the exercise.
- A training dated before today (Zagreb) is saved as completed (`completedAt` = its date), a later one as
  planned. The coach in their client profile sees both in `GET /trainings`.
- A training whose name is already on that day (saved before or earlier in the file) is skipped.
- A training with any bad row (date, number, unknown exercise…) is skipped whole; `issues` lists the rows.
- CSV: separator `;`, `,` or tab (whichever the header has most of), quotes as usual, UTF-8 or Windows-1250.

