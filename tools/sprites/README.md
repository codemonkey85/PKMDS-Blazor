# Sprite selection

Black/White and Black 2/White 2 share a sprite directory upstream. That directory also contains retro-style artwork for species and forms introduced after Gen V. The app checks the selected game's PKHeX personal table before using a sprite from that directory. The publisher and scheduled monitor use the union of the paths that the app can request for the two game families.

If the Gen V roster check or filename mapping changes, regenerate the shared allowlist from the repository root:

```sh
dotnet run tools/sprites/generate-gen5-sprite-paths.cs
```

CI checks that `tools/data/gen5-sprite-paths.txt` matches the generator. Regenerating the allowlist does not change the deployed sprite collection. The publisher omits unused Black/White files when generating a new manifest. Keep the old collection intact for rollback.
