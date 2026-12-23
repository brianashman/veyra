# Natural days: richer background activity

**Goal.** Background activity that reads like people: not everyone behaves the same, the day has a lunch break, some
people mistype more than others, and now and then someone signs in on a colleague's computer.

**What changes** (only when asked for):
- Each person has habits that hold for the whole run: how early they arrive, how often they mistype, and a few sites
  they visit more than the rest.
- A lunch break of 30 to 60 minutes around midday, with no browsing.
- Occasionally a short sign-in on a colleague's workstation (about once in 40 working days per person).

**How old results stay identical.** It is opt-in: `RunSpecification.NaturalDays`, `veyra generate --natural-days`,
recorded in `spec.json` only when on. Off is the default, takes the old code path and draws the same random numbers.
Investigations and saved runs never turn it on. New draws use their own stream names, so turning it on does not
reshuffle unrelated activity.

**How it is tested.** Off: the event files of a fixed seed per scenario are compared byte for byte with those made
before the change. On: every built-in scenario still passes its own checks over several seeds; the same seed gives
the same files twice; a lunch hour is quieter than the hour before; a sign-in on another machine occurs. A sample
day is also read by hand.

**Checked (2026-12-23).** Event files with it off matched byte for byte for all three scenarios; 452 tests passed; over
18 runs about three people per run signed in on a second computer, and workstation DNS lookups dipped by about a third
over the lunch hours.

**Not included.** Screen lock and unlock events (they need new event types), meetings, holidays per person.
