# Whole-Bank Editor Plan

This note is for building a real whole-bank editor inside HMA instead of
trying to fake it from exported HTML alone.

## What HMA Already Has

HMA already contains most of the hard parts needed for a bank-wide editor.

- `AllMapsModel.Create(...)`
  - Loads the map bank table and exposes banks/maps as `MapModel`s.
  - File: `src/HexManiac.Core/Models/Map/MapModel.cs`

- `MapModel`
  - Gives access to:
    - `Layout`
    - `Events`
    - `Connections`
    - `Blocks`
  - File: `src/HexManiac.Core/Models/Map/MapModel.cs`

- `BlockMapViewModel`
  - This is the real editable map unit.
  - It already knows how to:
    - render blocks
    - render events / OW markers
    - resize maps
    - repoint data
    - create/remove connections
    - follow connections
    - create new maps for warps
  - Files:
    - `src/HexManiac.Core/ViewModels/Map/BlockMapViewModel.cs`
    - `src/HexManiac.Core/ViewModels/Map/MapRepointer.cs`
    - `src/HexManiac.Core/ViewModels/Map/MapSlider.cs`

- `MapEditorViewModel`
  - Already supports limited multi-map visibility using neighbors.
  - Important methods:
    - `GetNeighborDepthForScale(...)`
    - `IsNeighborDepthAffordable(...)`
    - `GetMapNeighbors(...)`
    - `RefreshConnectionButtons()`
  - File: `src/HexManiac.Core/ViewModels/Map/MapEditorViewModel.cs`

## Key Observation

The current editor is not "single-map only" in concept. It is already a
single **primary** `BlockMapViewModel` plus a temporary neighbor render
system.

That means the right upgrade path is not "replace HMA map editing."

The right path is:

1. Keep `BlockMapViewModel` as the editable map unit.
2. Replace the ad-hoc neighbor rendering with a real bank-wide composition
   layer.
3. Route edit actions into the currently targeted child map.

## Why The HTML Builder Hits A Wall

The external HTML atlas/builder is useful for layout planning, but it cannot
do HMA-native editing because it does not own:

- map data pointers
- layout mutation
- repoint logic
- event editing
- connection authoring
- tile/block editing state

Those all already live in HMA.

So the bank-wide editor should live in HMA and only use the external atlas
ideas as reference.

## Recommended Architecture

### Phase 1: Bank Layout Model

Add a dedicated layout/composition model for one bank.

Suggested types:

- `BankAtlasEntry`
  - `int Group`
  - `int Map`
  - `int PixelX`
  - `int PixelY`
  - `bool Locked`

- `BankAtlasModel`
  - owns all map placements for one bank
  - can build initial placements from connection data
  - can apply manual overrides
  - can answer:
    - which map is under this canvas pixel?
    - where should map previews be drawn?

This should use:

- `AllMapsModel`
- `MapModel.Connections`
- existing connection direction math

### Phase 2: Bank Editor ViewModel

Create a new top-level VM, likely parallel to `MapEditorViewModel`.

Suggested name:

- `BankEditorViewModel`

Responsibilities:

- hold the active bank index
- own many child `BlockMapViewModel`s
- own a `BankAtlasModel`
- expose one large editable canvas/viewport
- translate mouse coordinates from atlas space into child-map local space

Important design choice:

- Do **not** make this a fake stitched bitmap only.
- It should keep real child `BlockMapViewModel`s alive so edits go to the ROM.

### Phase 3: Focused Editing

Bank editing should act like this:

- click a map inside the bank atlas
- that child map becomes the active edit target
- tile paint / selection / event operations forward into that child
- other maps remain visible for context

This gives the "see the whole bank at once" benefit without rewriting every
map editing tool from scratch.

### Phase 4: Bank-Level Operations

Once the atlas VM exists, add bank-aware actions:

- add a new map to current bank
- resize current selected map
- drag maps to reposition atlas layout
- create/remove connections between visible maps
- snap maps by connection edges
- open selected child map in standard single-map editor when needed

Most of this should reuse:

- `MapRepointer`
- `ConnectionSlider`
- `BlockMapViewModel.CreateMapForWarp(...)`

### Phase 5: Optional External Layout Save

Because some hacks have dirty/incomplete connection data, allow optional
manual layout persistence in an external sidecar file.

Suggested format:

- JSON

Suggested data:

- bank
- map
- pixel position
- locked/manual flag

This matches the external HTML builder workflow and gives a bridge between
planning and in-editor work.

## Important Constraints

- Do not try to load the entire game world at once first.
  - Start with one bank only.

- Do not try to merge all maps into one giant mutable blockmap.
  - That would fight all existing HMA edit logic.

- Do not rewrite block rendering from scratch.
  - Reuse `BlockMapViewModel`.

- Do not rely only on raw connection data for final layout.
  - Many hacks have junk/incomplete connections.
  - Allow manual placement overrides.

## First Real Implementation Step

The first code step should be:

1. build `BankAtlasModel`
2. instantiate one `BlockMapViewModel` per usable map in a bank
3. render them all on one canvas with no editing yet
4. hit-test atlas coordinates back to child maps

If that works, the rest becomes incremental instead of speculative.

## Files To Read First

- `src/HexManiac.Core/Models/Map/MapModel.cs`
- `src/HexManiac.Core/ViewModels/Map/BlockMapViewModel.cs`
- `src/HexManiac.Core/ViewModels/Map/MapEditorViewModel.cs`
- `src/HexManiac.Core/ViewModels/Map/MapRepointer.cs`
- `src/HexManiac.Core/ViewModels/Map/MapSlider.cs`
- `src/HexManiac.Core/ViewModels/Map/HackMapCompatibility.cs`

