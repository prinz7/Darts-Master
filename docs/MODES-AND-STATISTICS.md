# Game modes and statistics

The "Since" column refers to the milestones in [PLAN.md](PLAN.md).

## Training without a board

| Key | Mode | Procedure | Since |
|---|---|---|---|
| `mental.remaining` | Work out the remaining score | The current score and three darts are shown. The question is the sum, the new score or both. | M2 |
| `mental.checkout` | Find the checkout | A score that can be checked out is shown. The player enters the darts. | M2 |

**Settings:** number of tasks or time limit, score range, what is asked, single, double or master out, number of darts available.

**Rules**
- After a wrong answer the player may try again or skip. Every attempt is stored.
- For checkouts, every route that follows the rules and uses no more than the given number of darts is correct. The app then also shows a recommended route.
- With double out and three darts, 170 is the maximum. 159, 162, 163, 165, 166, 168 and 169 cannot be checked out. Such tasks are never set.
- Pauses do not count towards the answer time.

**Statistics:** share correct at the first attempt, errors per task, mean and median time to the correct answer, as a trend and by score range, plus the tasks most often answered wrongly.

## Training with a board

| Key | Mode | Procedure | Since |
|---|---|---|---|
| `board.singles` | Singles in order | 1 to 20, optionally with bull | M5 |
| `board.doubles` | Doubles in order | D1 to D20, optionally with bull | M5 |
| `board.scoring` | Scoring | fixed number of visits at one target, e.g. T20 | M5 |
| `board.checkout` | Checkout practice | check out random scores from a chosen range | M5 |
| `board.ladder` | +10/−1 | one visit per score, starting at 21: a checkout raises the next score by 10, otherwise it falls by 1; ends after a fixed number of visits | 0.9 |
| `board.bobs27` | Bob's 27 | well-known doubles training with a score | later |

In the "in order" modes the player chooses whether to stay on a target until it is hit or to throw exactly three darts at each.

In +10/−1, scores that cannot be checked out with three darts are skipped downwards: 159 is followed by 167, 164 by 161. The score never falls below the lowest or rises above the highest possible checkout. The final score is the one that would come next after the last visit.

**Statistics:** hit rate overall and per target, darts per run, best values, trend. Because the target is stored, the statistics also show where misses go.

## Play

| Key | Mode | Since |
|---|---|---|
| `play.x01` | 301, 501, 701 or any start score | M3 |
| `play.cricket` | Cricket | later |

The computer can take part as an opponent with adjustable average and adjustable checkout rate (D-16).

**X01 settings:** start score, straight/double in, single/double/master out, sets and legs each as "best of" or "first to", participants and their order; the first one starts. The deciding set can optionally require a margin of two legs, with one last leg deciding at 5:5.
**Default:** 501, straight in, double out, first to 3 sets, first to 3 legs. This matches the first two rounds of the PDC World Championship 2026/27 (best of 5 sets, best of 5 legs).
**PDC World Championship preset:** choosing a round determines the number of sets to win: 3, 3, 4, 4, 5, 6 and 7 in the final. From round 2 on, the deciding set requires a margin of two legs, in round 1 it does not.

**Rules**
- The throw alternates with every leg, and the throw in the first leg of a set alternates with every set.
- Bust: score below 0, with double/master out also a score of 1, or 0 without a valid last dart. The score from the start of the visit applies again.
- Participants are profiles, guests or the computer. Playing alone is possible; then only the player's own values count and no wins.
- Every dart is entered individually. Undo takes back dart by dart, even across the end of a visit.

**Entry:** buttons for 1 to 20, bull and miss with toggles for double and triple, plus full keyboard control. A clickable board may follow later.

## Definition of the metrics

The formulas are in `DartsMaster.Domain` and are tested with fixed sample matches.

| Metric | Definition |
|---|---|
| 3-dart average | points scored ÷ darts thrown × 3. A bust visit counts as 0 points and 3 darts. |
| First 9 average | as above, only the first 9 darts of each leg |
| Checkout attempt | a dart that could have finished the leg with a double: an even score from 2 to 40. At 50 only if bull or outer bull was hit or it was the last dart of the visit. |
| Checkout rate | legs finished with a double ÷ checkout attempts, shown together with both numbers, e.g. 75.0% (3/4) |
| Triple-less visit | complete visit without a triple that started above 170 |
| High visits | number of 60+, 100+, 140+ and 180 |
| High finish | highest score checked out in one visit |
| Best leg | fewest darts for a leg won, separately per start score |
| Win rate | matches won ÷ matches finished with at least two participants; matches against the computer are shown separately |

Three definitions are a matter of judgement:
- **Checkout attempt at 50:** The app cannot know whether the player aimed at the bull or set up a double. The field `dart.checkout_attempt` allows a manual correction later.
- **Triple-less only above 170:** Below that, players often aim at singles and doubles on purpose.
- **Double in:** Darts before the opening double count towards the average but score 0 points.

## Statistics view

- Areas: overview, play, training with a board, training without a board, session history. Single sessions can be deleted in the history.
- Filters: period or the last 10, 20, 50 or 100 sessions, mode, start score, alone or against others. The number applies after the other filters. The page opens with the last 20 sessions.
- For every metric the current value and the comparison with the previous period, or with the same number of sessions before; trends for the most important ones.
- Trends show one point per day for a period, and one point per session for the last sessions.
- Aborted matches: darts count towards averages and hit rates, not towards the win rate.
