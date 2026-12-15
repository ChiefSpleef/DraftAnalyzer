# DraftAnalyzer

**Version 2.0.0 - [Beta]**

Version 2 follows the original analyzer (v1).

Parse Pokémon Showdown draft-league seasons into rosters, matches, games, and ordered battle events. The .NET 8 core library can also serve a future XAML app.

The CLI prints the version at startup. To check it without importing a season, run `dotnet run --project src/DraftAnalyzer.Cli -- --version`.

## Import a season

This example reads a season's local files from the ignored `data/` directory.

```powershell
dotnet run --project src/DraftAnalyzer.Cli -- --season data/replays --league data/league.json --transactions data/transactions
```

The replay directory contains `w1`, `w2`, ... folders, each with one subfolder per match. Each match contains its complete best-of-three replay set. Game numbers come from the replays' best-of-three headers, and the importer orders the games.

`--league` is required. Omit `--transactions` for a league with no roster changes. An invalid transaction or match stops import with an error identifying the affected week or folder.

From C#, call `SeasonImporter.Import(replayDirectory, leagueFile, transactionsDirectory)`. It returns the imported `League`.

## Metadata

`examples/league.json` contains fictional teams, rosters, coaches, and replay usernames. `examples/transactions/week-02.json` shows a trade between those teams.

Species names identify players within the league, and team codes identify teams. Each species has one league identity and can belong to only one team at a time. Rosters contain 8–12 players. Coach replay names default to the coach name when omitted. Names match without regard to case.

The optional `aliases` object maps replay labels to canonical species names on starting rosters.

Each weekly JSON file has a `week` and a `transactions` list. Each transaction moves a canonical `player` from `fromTeam` to `toTeam`, with `null` representing free agency. Both directions of a trade are entries in the same file. All movements are validated together against starting ownership and final roster sizes before being applied.

Transactions take effect before that week's matches. Old game rosters retain their membership after later trades.

## Model and queries

- `League.Players[species]` holds a stable `Player`, including after a drop to free agency.
- `PlayerState` holds that player, nickname, current form, and HP as a percentage double from 0 to 100.
- Each `GameEvent` links its before and after `BattleState` and preserves its replay command, arguments, and line number. Adjacent events share boundary states.
- Each turn has its starting state and ordered events. Events before the first turn are in `BattleReplay.SetupEvents`.
- `BattleMatch` contains its games and score. A match requires two wins, games numbered from 1 without gaps, and no games after the deciding win.
- `League.Weeks`, `League.Matches`, and `Team.Matches` index season data. Game keys use week, matchup, and game number.
- `BattleReplay.Roster1` and `Roster2` copy full game rosters. Teams and players expose these historical records through `Rosters[gameKey]`.

Use `GetGames(week)`, `GetMatches(week)`, or their inclusive `(firstWeek, lastWeek)` overloads on leagues, teams, and players. Player queries include games where the player was rostered, including bench players.

Membership queries work even without replays for that week. Use `player.GetTeam(week)`, `player.GetTeams(firstWeek, lastWeek)`, `team.GetRoster(week)`, or `team.GetRosters(firstWeek, lastWeek)`. A player's team is null during free agency. `League.GetWeek(week)` and `GetWeeks(firstWeek, lastWeek)` return roster, game, and match snapshots together.

## Free agency

`league.GetFreeAgents(week)` returns a read-only, species-sorted snapshot of known league players who are absent from every team's roster in that week. `player.IsFreeAgent(week)` checks the same weekly ownership. `league.GetWeek(week).FreeAgents` and the snapshots in `GetWeeks(firstWeek, lastWeek)` expose the pool alongside team rosters, including weeks without games.

```csharp
var available = league.GetFreeAgents(4);
bool isAvailable = league.Players["Squirtle"].IsFreeAgent(4);
var weeklyPool = league.GetWeek(4).FreeAgents;
```

The pool contains identities recorded in starting rosters or transactions, rather than a complete eligible Pokédex. After a later signing introduces a species to the registry, historical queries also identify it as unrostered before that signing. A captured pool or weekly snapshot retains the players known when it was created.

Drops use `toTeam: null`; signings use `fromTeam: null`. Dropping a Pokémon retains its existing `Player`, earlier game rosters, damage credit, participation, and calculated stats. Signing it again with the same or a different team reuses that identity. Free agency is a week-specific membership status; it does not create a team, coach, or additional roster. Historical statistics retain the teams represented in those games.

Transactions remain the source of roster changes. Replays are resolved against the roster for their week, so a currently unrostered Pokémon still parses in an earlier game where it belonged to a team. A replay species missing from that week's metadata requires a metadata correction rather than an inferred signing.

Pokémon leaderboards display affiliation at the selected range's **final week**. Use `LeaderboardLabels.Affiliation(player, lastWeek)` to get that week's team code or `"FA"`. For example, a player dropped in week 3 shows its old team on a weeks 1–2 report and FA on a weeks 1–3 report. A later signing updates subsequent ranges to the new team. Pass the requested final week explicitly, including when that week has no games or qualifying damage.

Apply this same display rule to both total-damage and calculated-stat rows:

```csharp
string damageLabel = LeaderboardLabels.Affiliation(damageEntry.Player, lastWeek);
string statLabel = LeaderboardLabels.Affiliation(statEntry.Subject, lastWeek);
```

Affiliation labels describe roster membership as of the report cutoff. `DamageCredit.SourceTeam`, participation teams, and `DamageLeaderboardEntry.Teams` retain the original contributing teams for attribution and audits; team totals continue to sum the contributions made while representing each team.

## Turn participation

`TurnParticipation.PlayerTurns(games)` and `TeamTurns(games)` in `DraftAnalyzer.Core.Analytics` derive read-only participation records from each `TurnSnapshot.StartState`.

- Each occupied slot at turn start contributes one player-turn, regardless of moves, misses, protection, or damage. A switch-out or faint during that turn retains its participation; an incoming Pokémon first counts at the next turn marker if still active.
- Solo and duo describe ally presence at turn start. A mid-turn ally faint or replacement affects the next turn's classification. Position swaps retain player identity and update starting slots on the next turn.
- Each occupied side contributes one team-turn, with `ActiveCount` of 1 or 2. An empty side contributes none. A duo team-turn contributes two player-turns; a solo team-turn contributes one.
- Participation excludes setup events and rostered bench players. Teams come from the replay's historical rosters, independently of sorted matchup keys.

```csharp
var games = league.GetGames(1, 9);
var playerTurns = TurnParticipation.PlayerTurns(games)
    .Where(turn => turn.Player == league.Players["Squirtle"])
    .ToArray();

int activeTurns = playerTurns.Length;
int soloTurns = playerTurns.Count(turn => turn.IsSolo);
int duoTurns = playerTurns.Count(turn => turn.IsDuo);

var teamTurns = TurnParticipation.TeamTurns(games)
    .Where(turn => turn.Team.Code == "ALPHA");
```

Player records expose their player, historical team, slot, original active/ally snapshots, and shared `TeamTurn` record. Both record types link the original replay, turn, and starting state, allowing further queries by game, week, teammate, field condition, or HP. These are turn-start exposure counts; conditions and ally presence at the moment of a move or damage event remain available through the existing event snapshots.

## Calculated stats and qualifiers

`CalculatedStat<T>` names a calculation function, its unit, whether higher values rank first, and its ranking/display precision (`DecimalPlaces`, default 2, valid range 0–15). Ratios such as KOs per damage can select six decimal places to avoid false ties. `StatQualifier<T>` names an eligibility predicate. They can operate on players, teams, turns, or any other subject type; calculations capture their selected evidence without requiring an analyzer class for each model.

The first calculated stat is **damage per active turn**: total credited opponent damage divided by turn-start participation. Its numerator includes direct, delayed, defensive, and residual damage, including damage credited after the source leaves the field. Self/allied damage and unknown sources are excluded. A participating Pokémon with no damage has a rate of zero; a Pokémon with no counted turns has an undefined (`null`) rate, even if it dealt damage after entering during a turn.

```csharp
var games = league.GetGames(1, 9);
var damage = DamageAnalytics.OpponentDamage(games).ToArray();
var turns = TurnParticipation.PlayerTurns(games).ToArray();

var stat = DamageAnalytics.DamagePerTurn(damage, turns);
var minimumTurns = TurnParticipation.MinimumPlayerTurns(turns, 10);
var subjects = league.Players.Values.OrderBy(player => player.Species);
var leaders = StatLeaderboard.Rank(subjects, stat, minimumTurns);
```

The stat and minimum-turn qualifier build query-local lookups once. `MinimumPlayerTurns` is inclusive: exactly ten selected turns qualifies. Supply the same selected participation records to the stat and qualifier so both use the intended denominator. The damage and turn collections define the numerator and denominator independently; conditional rates can deliberately select damage under a condition and either all active turns or a specified subset of turns.

Custom stats and qualifiers are functions wrapped in metadata, for example `new StatQualifier<Player>("Species starts with S", player => player.Species.StartsWith('S'))`. Pass multiple qualifiers to `Rank` to require all of them. Qualification happens before scoring. Rankings omit undefined and non-finite values, retain genuine zeroes, and use competition ranks based on values rounded to the stat's `DecimalPlaces`. Equal displayed scores preserve the input subject order; order subjects by species for alphabetical ties. `StatLeaderboardEntry.Value` retains the full-precision result.

Season and match rates divide combined damage by combined turns, rather than averaging game-level rates. Use the games from the desired league, team, match, or week range as input; when reporting an individual team's production, also restrict credits and participation to that historical team.

For custom combinations, select the evidence first and capture lookups in calculation and qualifier functions:

```csharp
var games = league.GetGames(5, 7);
var d = DamageAnalytics.OpponentDamage(games).ToLookup(context => context.Source!);
var k = KnockoutAnalytics.OpponentKnockouts(games).ToLookup(context => context.Source!);
double Damage(Player player) => d[player].Sum(context => context.Amount);
double KOs(Player player) => k[player].Sum(context => context.Amount);

var ratio = new CalculatedStat<Player>("KOs per damage", "KO / HP percentage point",
    player => Damage(player) == 0 ? null : KOs(player) / Damage(player), DecimalPlaces: 6);
var ranked = StatLeaderboard.Rank(league.Players.Values.OrderBy(player => player.Species), ratio,
    new StatQualifier<Player>("At least 50 damage", player => Damage(player) >= 50),
    new StatQualifier<Player>("At least 1 KO", player => KOs(player) >= 1));
```

`DamageConditions.FieldHas(FieldEffectKind.Terrain)` selects the union of all active terrains. Apply it to damage contexts and to `ko.DamageContext` for KO contexts, then calculate Basic Output as `100 * KOs(player) + Damage(player)`. The default `Dealt` timing measures events occurring during terrain; it does not assert that terrain boosted them. Replaced terrains do not double-count an event. Use the selected range's final week for affiliation labels (week 7 above).

## Offensive rating

`OffensiveAnalytics.Contributions(games)` derives offensive components from existing opponent damage/KO credits and confirmed substitute hits. `BattleOutput.Points` applies this formula:

```text
Damage + 60*KOs + 5*Hits + 15*FullHpBreaks + 5*SubstituteHits + 20*SubstituteBreaks
```

Damage uses HP percentage points and includes direct, delayed, defensive and residual damage. Ordinary hit and full-HP break bonuses apply only to direct attacks, including delayed attacks at impact. Each repeated hit and spread target counts separately. A full-HP break is observed HP changing from 100 to below 100; a lethal full-HP hit also earns its hit, break and KO points. A zero-observed-loss direct hit earns hit points, but no break bonus. Shared attacks split hit/break bonuses using the original causal fractions, preserving one total hit/break per target. Friendly and self-inflicted output is excluded.

`BattleReplay.SubstituteHits` records each confirmed substitute-damage or break announcement, with its current move, target and original event. A substitute hit earns 5 points; a breaking hit earns 25 total. These replace ordinary HP-hit bonuses for that strike and invent no hidden HP damage. Blocked status moves, silent removal, and Ice Face activation earn no points. The existing action-boundary rules prevent stale move attribution.

`OffensiveAnalytics.PlayerTurns(games)` assigns every contribution to each Pokémon on its source team's field **at the scoring event**, so both allies receive the combined output. A switching-out Pokémon receives only output before departure; the incoming Pokémon receives output after arrival. Residual or delayed output from an off-field source benefits its side's current occupants. KO output uses the lethal HP-loss snapshot, even if the faint announcement occurs later. Solo occupants receive the same side output without an absent ally being invented.

For this metric, a denominator turn means **any on-field presence**: a Pokémon present at the start or in any event snapshot receives one game/turn record, including incoming and departing Pokémon and replacements between turn markers. It receives zero points for parts of the turn spent off the field. Slot swaps or re-entry do not duplicate the turn. This differs from the existing `TurnParticipation` turn-start denominator; those records retain their original definition.

```csharp
var games = league.GetGames(1, 9);
var turns = OffensiveAnalytics.PlayerTurns(games);
var counts = turns.GroupBy(turn => turn.Player)
    .ToDictionary(group => group.Key, group => group.Count());
var stat = OffensiveAnalytics.Rating(turns);
var leaders = StatLeaderboard.Rank(
    league.Players.Values.OrderBy(player => player.Species), stat,
    new StatQualifier<Player>("At least 20 on-field turns",
        player => counts.GetValueOrDefault(player) >= 20));
```

Rating is summed combined output divided by summed presence turns. Qualifiers are inclusive; zero-output participants retain zero ratings and players with no turns have an undefined rating. `PlayerTurns(games, selectedContributions)` also supports selecting production before joining it to the same presence denominator. Contributions preserve causal ownership and original events, while `PlayerOutputTurn` exposes the original replay/turn, historical team, player, and all six credited components for inspection.

## Defensive rating

`DefensiveAnalytics` mirrors the offensive calculation using exactly the same `OutputContribution` evidence and `BattleOutput` weights. It assigns each contribution to its **target team's** on-field pair at the original scoring event. Damage, KO credit, hits, full-HP breaks, and Substitute hits/breaks become output allowed. A lethal hit's snapshot includes its victim, so the KO penalty reaches the victim and its then-current ally; a replacement does not inherit it. Receiving a Rocky Helmet or other opponent-owned reaction counts as allowance, just as dealing it counts as offensive output. Self-inflicted, friendly-fire and unattributed loss remain excluded on both sides.

```csharp
var games = league.GetGames(1, 9);
var turns = DefensiveAnalytics.PlayerTurns(games);
var counts = turns.GroupBy(turn => turn.Player)
    .ToDictionary(group => group.Key, group => group.Count());
var leaders = StatLeaderboard.Rank(
    league.Players.Values.OrderBy(player => player.Species),
    DefensiveAnalytics.Rating(turns),
    new StatQualifier<Player>("At least 20 on-field turns",
        player => counts.GetValueOrDefault(player) >= 20));
```

Defensive rating is combined output allowed divided by the same any-presence turn denominator used for offense, with **lower values ranking better**. `PlayerTurns(games, selectedContributions)` supports scoped allowance without changing the denominator. Both perspectives share one scoring and presence implementation; only the credited team and ranking direction differ. The neutral `BattleOutput`, `OutputContribution`, and `PlayerOutputTurn` records expose the original source, target, event, component totals and turn evidence.

## Net rating

Net rating is **offensive rating minus defensive rating**, with higher values ranking better. Both components must use the same selected games, contributions, and any-presence denominator. It is a calculated-stat function, requiring no additional parser facts or counters:

```csharp
var games = league.GetGames(1, 9);
var contributions = OffensiveAnalytics.Contributions(games).ToArray();
var produced = OffensiveAnalytics.PlayerTurns(games, contributions);
var allowed = DefensiveAnalytics.PlayerTurns(games, contributions);
var offense = OffensiveAnalytics.Rating(produced);
var defense = DefensiveAnalytics.Rating(allowed);
var net = new CalculatedStat<Player>("Net rating", "points per on-field turn",
    player => offense.Calculate(player) - defense.Calculate(player));
var counts = produced.GroupBy(turn => turn.Player)
    .ToDictionary(group => group.Key, group => group.Count());
var leaders = StatLeaderboard.Rank(
    league.Players.Values.OrderBy(player => player.Species), net,
    new StatQualifier<Player>("At least 20 on-field turns",
        player => counts.GetValueOrDefault(player) >= 20));
```

Subtract full-precision values before rounding the final rate. With the shared denominator, this equals `(total output produced - total output allowed) / presence turns`. Positive, zero and negative ratings are valid; if either component is undefined, net rating is undefined. Season and week-range results use the combined totals, rather than averaging individual game rates.

## Pace

Pace is **offensive rating plus defensive rating**, measuring combined output produced and allowed per on-field presence turn. Higher values indicate more activity in both directions. Using the same `offense`, `defense`, selected games, and presence `counts` as above:

```csharp
var pace = new CalculatedStat<Player>("Pace", "output points per on-field turn",
    player => offense.Calculate(player) + defense.Calculate(player));
var fastest = StatLeaderboard.Rank(
    league.Players.Values.OrderBy(player => player.Species), pace,
    new StatQualifier<Player>("At least 20 on-field turns",
        player => counts.GetValueOrDefault(player) >= 20));
```

With the shared denominator, this equals `(total output produced + total output allowed) / presence turns`. Add full-precision rates before rounding; if either is undefined, Pace is undefined. Zero is a valid rate. Live-pair credit, weights, affiliation cutoff and the inclusive twenty-turn minimum follow the other ratings. No new parser facts or counters are required.

## Damage tracking

`BattleReplay.Moves` lists move uses, including moves that miss or deal no damage. Each `MoveAction` identifies its user, team, game, turn, and original `GameEvent`. The event's `Before` snapshot preserves the context when the move was used.

`BattleReplay.Damage` contains one `DamageEvent` per active Pokémon's [`-damage` announcement](https://github.com/smogon/pokemon-showdown/blob/master/sim/SIM-PROTOCOL.md#minor-actions). `Amount` is the HP percentage before the event minus the percentage after it; it measures percentage points of HP lost. Spread targets and repeated hits have individual records linked to the same move. A displayed HP value can stay unchanged because of rounding, so a record can have an amount of zero.

Direct attack attribution follows the original parser: untagged damage belongs to the current move. A new move replaces that context; a replay spacer (`|`), turn boundary, switch, inability to move, or upkeep clears it. Persistent effects provide a separate attribution path for delayed and residual damage. `Cause` and original replay arguments remain available.

On a damage announcement, `[of] POKEMON` takes precedence over inferred move or effect ownership. The named Pokémon receives causal damage credit even when the cause is unfamiliar or no `[from]` label is present. This covers Rocky Helmet, Spiky Shield, Aftermath, Jaboca Berry, and future causes without a cause-name allowlist. The Pokémon losing HP remains `DamageEvent.Target`. `DamageCredit.ExplicitSource` and `ExplicitSourceTeam` preserve this attribution. One-off reactions have no attacking move or persistent application assigned. When the explicit source matches a confirmed persistent-move application, the credit also links that application and its originating move. Tags are read independently of their order.

Owners are resolved by side and nickname, including previously seen Pokémon that have fainted, switched out, or changed slots. A different current occupant of the old slot does not take their credit. An unknown or ambiguous owner leaves the damage uncredited and adds an `UnresolvedDamageOwner` review issue with the original event; the importer does not guess another source.

Each damage event has `Credits`, with one contribution per source application. A credit identifies its source Pokémon, source team, originating move when known, effect when applicable, and credited amount. Use these contributions when summing damage dealt: a single HP-loss event can have multiple contributors. `Source` is a convenience property returning a Pokémon only when all contributions have the same source. `IsFriendlyFire` indicates that at least one contribution comes from the target's team.

```csharp
BattleReplay game = league.GetGames(1)[0];
Player pokemon = league.Players["Squirtle"];

double damageDealt = (from hit in game.Damage
                     from credit in hit.Credits
                     where credit.Source == pokemon && credit.SourceTeam != hit.TargetTeam
                     select credit.Amount).Sum();
double damageTaken = game.Damage
    .Where(hit => hit.Target == pokemon)
    .Sum(hit => hit.Amount);
```

Damage taken includes recorded recoil, status, weather, and other tagged HP loss. Healing and `-sethp` announcements update HP snapshots without creating damage records. Benched HP and damage to substitutes are not measured by the current active-HP model. The measurements retain the precision available in the replay; rounded public HP cannot reveal exact HP loss. Setup damage uses turn 0.

`DamageEvent.IsSelfInflicted` distinguishes known self-caused loss. A resolved `[of]` owner equal to the damaged Pokémon is self-inflicted, including an unfamiliar cause. Without an owner tag, Life Orb, recoil, Dry Skin, and High Jump Kick crash damage are recognized as self-inflicted and receive no new offensive credit. Explicit ownership overrides this cause classification. Self-owned and allied contributions are excluded by the opponent-damage query above. `UnattributedAmount` still measures damage with no assigned source, so use `!hit.IsSelfInflicted` when reviewing losses whose source needs investigation rather than intentionally excluded self damage.

## Faints and knockout credit

`BattleReplay.Faints` records each explicit faint announcement, its victim and historical team, original event, confirmed lethal `Damage` when available, and `Credits`. Deaths count known victims once per announcement, including self-inflicted and friendly-fire faints; a revived Pokémon can faint again. Reaching zero HP without a faint announcement or ending a battle creates no additional deaths.

The confirmed lethal damage's sources receive the KO. Earlier damage earns no finisher credit. `KnockoutCredit.DamageCredit` preserves the original source, move and effect evidence. Shared KO amounts use `DamageCredit.Fraction`, the causal allocation before HP rounding: two equal contributors receive half each, while a setter responsible for two of three Spikes layers receives two thirds. KO fractions retain full precision even when the original damage amounts round to zero. Parent and child effect histories do not create additional KOs.

```csharp
var games = league.GetGames(1, 9);
var kos = KnockoutAnalytics.OpponentKnockouts(games).ToArray();
var stat = KnockoutAnalytics.TotalKnockouts(kos);
var nonzero = new StatQualifier<Player>("Positive KO credit", player => stat.Calculate(player) > 0);
var leaders = StatLeaderboard.Rank(
    league.Players.Values.OrderBy(player => player.Species), stat, nonzero);
var deaths = KnockoutAnalytics.Deaths(games);
```

Overall KO credit includes direct, delayed and indirect damage. `DamageScope.Direct` selects immediate and delayed attacks. Defensive KOs mirror damage ownership, including Rocky Helmet, Rough Skin, Iron Barbs, Spiky Shield, Aftermath, Jaboca Berry and Rowap Berry; filter with `ko.IsDefensive`. Unfamiliar explicitly owned damage still receives KO credit, with defensive categorization limited to recognized reaction causes.

`OpponentKnockouts` excludes self and allied credit. `FriendlyKnockouts` exposes allied credit separately, excluding self credit. Recoil, Life Orb, Dry Skin and High Jump Kick crashes are self-inflicted deaths without opponent credit. Confirmed self-sacrificing move context also handles Final Gambit, Explosion, Self-Destruct, Misty Explosion, Memento, Healing Wish and Lunar Dance without a separate HP-loss announcement. A failed move does not establish a sacrifice.

Faint attribution is resolved after delayed damage credit is complete. Matching requires a pending lethal loss for that victim, invalidated by healing, HP setting, switching, or a turn boundary. An unexplained faint or partially unknown damage source adds `UnattributedKnockout` for manual review; an unresolved victim adds `UnresolvedFaintTarget`. Such announcements remain in the model. Special causes without confirmed evidence are not assigned to an earlier unrelated attacker.

KO filters reuse the damage context and `ConditionTiming` settings. `Dealt` checks the lethal HP-loss event; `Applied` checks the originating attack/effect application. For example:

```csharp
var underTailwind = DamageConditions.SourceSideHas("Tailwind");
var selected = KnockoutAnalytics.OpponentKnockouts(
        games, DamageScope.Direct, ConditionTiming.Applied)
    .Where(ko => underTailwind(ko.DamageContext));
```

Use `LeaderboardLabels.Affiliation(entry.Subject, lastWeek)` for the displayed team/FA label while historical source teams retain the original KO attribution.

## Persistent damage effects

`BattleReplay.DamagingEffects` retains each confirmed application, including after removal, replacement, resolution, or the end of the battle. An application has its contributors, original move when known, application event and turn, scope, ending event and reason, and caused `DamageEvents`. `Contributors` records each source, team, move/source event, and any `OriginEffects` such as Toxic Spikes placements. `Source` is a convenience property returning a Pokémon only when all contributors agree. `DamageCredit.Contributor` identifies the corresponding source share, while `DamageCredit.Effect` identifies the application directly causing that loss. These histories live outside immutable battle-state snapshots.

`CreditedDamage` sums an application's own shares. A Toxic Spikes layer also exposes damage subsequently caused through its child poison applications; where one setter placed both layers, that setter's credit is divided between its origin layers for the layer histories. Parent and child histories overlap causally: use `game.Damage.SelectMany(hit => hit.Credits)` for totals, rather than summing damage across all parent and child effects.

Supported applications are Future Sight and Doom Desire, Fire Spin, Magma Storm, damaging Curse, Spikes and Toxic Spikes placements, Stealth Rock, Steelsurge, damaging major statuses (`brn`, `psn`, `tox`), confusion, and weather. Major statuses follow the Pokémon across switches; confusion ends when the affected Pokémon leaves or a confusion-ending event occurs. Weather replacement creates a new application; hazard removal ends existing layers. Court Change transfers active hazard ownership maps while retaining the original setter and `AppliedSide` in each historical record. Sources are nullable when the replay does not establish an owner. Other binding moves and item/ability damage without identifiable owners need further attribution support; their observed damage remains recorded.

Move secondary effects and explicitly attributed ability effects create status applications. `[of]` remains authoritative; a confirmed matching ability activation can supply an otherwise omitted ability owner. An unlabelled move-caused application retains the current move's user and move event. Missing ability owners, mismatched move labels, unobserved applications, and damage with no active matching status produce review issues rather than borrowing an unrelated move's source. Confusion reapplication gets a separate history; its user's departure does not remove it from its affected target. [Fatigue-marked confusion and item-caused self confusion](https://github.com/smogon/pokemon-showdown/blob/master/data/conditions.ts#L160-L193) retain their own Pokémon as source and receive no opponent-damage credit.

Toxic Spikes placements retain sources from the move, explicit owner, or [the immediately preceding Toxic Debris activation](https://github.com/smogon/pokemon-showdown/blob/master/data/abilities.ts#L5090-L5100), including activations before their owner's faint announcement. Poison applied during a recorded switch-in phase, with no competing explicit cause or current move, can inherit the active Toxic Spikes setters. Explicit move/ability attribution takes precedence over hazards merely being present. Both normal and bad poison damage can be announced as `psn`; the original application retains its severity.

A Toxic Spikes poison freezes the **distinct setters** present at application, dividing each subsequent damage tick equally among them. Two layers placed by the same Pokémon remain one setter. The child poison persists after the hazards are removed, transferred, or replaced, and a later setter never acquires existing poisons. Contributor origin links preserve the original layer and ability/move evidence. Multiple incoming Pokémon can each receive their own application before the next turn. Unknown layers retain unknown shares and require review; known setters do not absorb those shares. [Hazard absorption and removal](https://github.com/smogon/pokemon-showdown/blob/master/data/moves.ts#L19723-L19758) end the field applications without curing statuses they already caused.

Fire Spin and Magma Storm applications are confirmed by `-activate` (also accepting `-start`), and damaging Curse by `-start`. A move announcement or direct hit alone does not create or refresh an application. Each `PersistentMove` effect retains its affected `Target`, original source, application event, and originating move when known. Residual damage links back to that application, while the initial attack stays a separate direct-damage event. Curse's HP cost remains self-inflicted loss, excluded from opponent-damage totals.

Applications end on the corresponding `-end` announcement or when the affected Pokémon switches, is dragged out, or faints. [Bindings also end when their source leaves the field or faints](https://github.com/smogon/pokemon-showdown/blob/master/data/conditions.ts#L220-L249); Curse retains its original source after that source leaves. Position swaps preserve effects, and bindings on different targets remain independent. Curse and a binding can coexist on the same target. A newly confirmed binding replaces the previous binding application while preserving its history; an unconfirmed repeat use or a miss does not transfer ownership. No duration is guessed from turn counts.

Explicit application owners take precedence over the current move. Missing or ambiguous application sources and residual damage without a matching active application add review issues while retaining the measured HP loss. These cases do not inherit the latest unrelated move's source.

Delayed applications require a successful `-start` confirmation; failed uses create no effect. Future Sight and Doom Desire are grouped separately by their use turn and resolve two turns later. [Showdown announces the user at application and the affected slot at resolution](https://github.com/smogon/pokemon-showdown/blob/master/data/conditions.ts#L377-L430). The original user remains the source even after switching out, and the occupant at resolution receives the damage.

For multiple confirmed users of the same delayed move on the same turn:

- With users on opposing sides, the number of resolutions on each side must match the opposing users. Matching groups share damage only among opposing users.
- With users on the same side and no recorded ally target, those users share each resolved damage event equally.
- Explicit ally targets use a unique recorded slot mapping when available; ambiguous mappings require review.
- Resolution announcements count even when an attack is immune or misses and causes no HP loss.

Spikes damage is divided equally among active layers. Repeated placements by one Pokémon give that Pokémon one contribution per layer. Shared amounts are rounded to hundredths using midpoint rounding away from zero, with no preference for earlier setters. Single-source amounts retain their original precision. Observed `DamageEvent.Amount` is unchanged; `RoundingDifference` exposes the difference between that amount and the sum of rounded credits (for example, 10 split three ways gives 3.33 each and a difference of 0.01). `UnattributedAmount` exposes damage without a known source.

Ambiguous delayed resolutions retain their observed damage and receive no attacker credit. `BattleReplay.NeedsManualReview` and `ReviewIssues` flag them without stopping season import. Each issue includes a code, explanation, and original events for later inspection; the CLI also prints the flagged game and issue.

## Conditional damage analytics

`DraftAnalyzer.Core.Analytics` queries the existing credits and snapshots. Damage scope and condition timing are independent:

| Metric | Scope | Timing |
| --- | --- | --- |
| Damage during | `All` | `Dealt` |
| Damage applied during | `All` | `Applied` |
| Direct damage during | `Direct` | `Dealt` |
| Direct damage applied during | `Direct` | `Applied` |

`Direct` includes immediate attack damage and confirmed delayed attacks such as Future Sight and Doom Desire. Trapping ticks, status/confusion damage, hazards, weather, and one-off item/ability reactions are indirect, even when their credits retain an originating move.

`Dealt` evaluates the state immediately before HP loss. `Applied` evaluates the state immediately before the confirmed effect application, or the original move for an immediate attack. Once an application qualifies, its later damage qualifies after the condition ends or its source leaves the field. A reaction with no separate application is evaluated when it occurs. Toxic Spikes poison uses the poison application's state; the parent hazard placements remain accessible through `Contributor.OriginEffects`.

```csharp
using DraftAnalyzer.Core.Analytics;

var games = league.GetGames(1, 9);
var qualifying = DamageAnalytics.OpponentDamage(
        games, DamageScope.Direct, ConditionTiming.Applied)
    .Where(DamageConditions.SourceSideHas("Tailwind"));
var leaders = DamageAnalytics.RankPlayers(qualifying);
```

Change the two enum values to select any of the four metrics. `OpponentDamage` yields one `DamageContext` per known opponent-directed credit; self/allied damage and unknown sources are excluded. `Amount` preserves the existing credit's precision and share. Each context exposes the original replay, damage, credit, application event, selected condition event, and state. Shared applications are filtered separately without redistributing excluded contributors' shares. For raw HP-loss totals, sum `DamageEvent.Amount` once per event instead of once per contributor.

`SourceSideHas` checks the credited source's team in that replay, including when its Pokémon is benched. `TargetSideHas` checks the damaged team's conditions, and `FieldHas` checks global conditions such as `"Trick Room"`, `"Electric Terrain"`, or replay weather names such as `"RainDance"`. Names match without regard to case. Chain `Where` calls to combine conditions, or supply a predicate using `DamageContext.State` for other snapshot properties. These queries measure recorded condition presence rather than calculating a condition's causal damage bonus.

`RankPlayers` combines a Pokémon's qualifying contributions across team stints, retains the contributing teams, and returns competition ranks using totals rounded to hundredths (ties sorted by species). The `Damage` value retains full precision. Pass games from the desired week range, match, or team to change the report's scope.

Run the package-free regression checks with `dotnet run --project tests/DraftAnalyzer.Core.Tests`.
