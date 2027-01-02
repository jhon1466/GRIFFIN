# Local GM loadout tests

Run the editor tests with Node 24 from the repository root.

```powershell
Push-Location 'griffin tools'
npm ci
npm test
node tests/loadout-fixtures.mjs | Set-Content -Encoding utf8 "$env:TEMP/griffin-gm-kits.json"
Pop-Location
```

The database smoke test requires the .NET 8 SDK, a local copy of the game tables in a `Resources/Tables` directory and a **disposable** PostgreSQL cluster on loopback. Create a role named `gm_smoke` with permission to create and drop its own databases. Set `GM_SMOKE_PORT` and `GM_SMOKE_PASSWORD` for that cluster. Do not point the test at a game server. It creates a uniquely named database and drops that database on exit.

```powershell
dotnet run --project tests/GmLoadoutSmoke -- 'path/to/Resources' "$env:TEMP/griffin-gm-kits.json"
```

The fixture generator uses the same TypeScript payload builders as the editor. The smoke test reads data back through fresh contexts, including the packed stats and protobuf representation. It checks all three presets, character and weapon ownership, stored and replaced parts, invalid and stale requests, independent upgrades, account isolation and rollback when the second save fails.

The transaction covers one loadout request. Existing grants for dolls, resources and skins remain separate operations in a combined grant. After a failure, reload the account and check the completed steps before submitting again.
