# Trail Atlas · Offline maps

**Outcome** Hikers can open a saved trail without a signal.

**Status** In review · **Updated** April 8

## Goal and users

A hiker who downloaded a route at home should be able to find the next turn at a fork, even after restarting the app in airplane mode.

## Scope

- **In this version** Save a route, its map and the trail markers together.
- **Out of scope** Turn-by-turn directions and sharing routes.
- **Keep working** Online maps and existing bookmarks.

## User flow

Open a route and choose **Save offline**. Show progress, then **Ready offline**. If the download stops, keep the previous copy and offer **Retry**.

## Requirements

- **R1** A saved route opens after a restart without a connection.
- **R2** An interrupted update leaves the last complete map available.

## Acceptance checks

- **R1** Save Cedar Ridge, enable airplane mode and restart. Open the route. The trail, both forks and the water stop are visible.
- **R2** Interrupt an update halfway through. Reopen the route. The previous map opens and the update can be retried.

## Constraints and dependencies

Use the existing route IDs. Store downloads on this device. The map license must allow offline use before release.

## Decisions and open questions

- **Decided** April 8 · Save each route separately so hikers can control storage use.
- **Open** Should updates use cellular data? Start with Wi-Fi only until we agree on a download limit.

## Related work

The release checklist tracks the offline test for R1 and the interrupted update test for R2.
