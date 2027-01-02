# Lobby progress checks

Run from the repository root with a matching local game server resource directory.

~~~sh
dotnet run --project tests/LobbyProgressSmoke -c Release -- "<Resources>"
~~~

The argument is the directory containing the `Tables` folder. This test uses synthetic accounts, an in-memory inventory and the real reward, heat, building and store services. No client, database, network access, payment provider or packet capture is needed to run the compiled test.

The fixtures cover a fresh floor and a previously played floor, two store receipts, repeated orders, overlapping bundles, clearing at the heat cap, saved placements, simultaneous retries and level rewards that grant another piece of furniture. The catalog checks are tied to the current CN tables. Review counts, XP totals and receipt fixtures when updating the tables.

The optional account state key `lobby.uncredited-store-furniture.v1` holds a list of furniture item IDs for installations where inventory was prefilled without granting ambience. Only an explicit purchase consumes a pending credit. Ordinary saves have no such list. This change performs no bulk migration or retroactive grants.
