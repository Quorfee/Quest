const test = require("node:test");
const assert = require("node:assert/strict");
const Quest = require("./game.js");

test("world generation is repeatable and edits persist", () => {
  const game = Quest.create(42);
  const other = Quest.create(42);
  assert.equal(Quest.blockAt(game, 1, 0, 1), "wood");
  assert.equal(Quest.blockAt(game, 12, -9, 1), Quest.blockAt(other, 12, -9, 1));
  assert.match(Quest.execute(game, "Hit Tree With Axe"), /collect wood/);
  assert.equal(Quest.blockAt(game, 1, 0, 1), null);
  assert.match(Quest.execute(game, "place wood up"), /place wood/);
  const loaded = Quest.load(JSON.stringify(game));
  assert.equal(Quest.blockAt(loaded, 1, 0, 1), null);
  assert.equal(Quest.blockAt(loaded, 0, 0, 2), "wood");
});

test("mine, craft and complete the beacon quest", () => {
  const game = Quest.create(1);
  assert.match(Quest.execute(game, "mine east"), /collect wood/);
  game.changes["0,-1,1"] = "wood";
  assert.match(Quest.execute(game, "hit tree with axe"), /collect wood/);
  assert.match(Quest.execute(game, "mine down"), /collect earth/);
  Quest.execute(game, "down");
  assert.match(Quest.execute(game, "mine down"), /collect stone/);
  Quest.execute(game, "down");
  assert.match(Quest.execute(game, "mine down"), /collect stone/);
  assert.match(Quest.execute(game, "craft beacon"), /craft a beacon/);
  assert.match(Quest.execute(game, "use beacon"), /altar/);
  Quest.execute(game, "up");
  Quest.execute(game, "up");
  Quest.execute(game, "east");
  Quest.execute(game, "east");
  Quest.execute(game, "east");
  assert.match(Quest.execute(game, "use beacon"), /answering lights/);
  assert.equal(Quest.load(JSON.stringify(game)).completed, true);
});

test("save data is editable but malformed data is rejected", () => {
  const game = Quest.create(2);
  game.inventory.gold = 1000000;
  assert.equal(Quest.load(JSON.stringify(game)).inventory.gold, 1000000);
  assert.match(Quest.execute(game, "inventory"), /gold: 1000000/);
  for (const changes of [{ "0,0,1": "stone" }, { "1,2,3": "lava" }, { "__proto__": null, "01,0,0": null }]) {
    assert.throws(() => Quest.load(JSON.stringify({ ...game, changes })));
  }
  assert.throws(() => Quest.load(JSON.stringify({ ...game, inventory: { stone: -1 } })));
  assert.throws(() => Quest.load(JSON.stringify({ ...game, position: [1, 2, null] })));
});

test("invalid commands and world boundaries do not crash or mutate state", () => {
  const game = Quest.create(3);
  for (const command of ["constructor", "go toString", "look __proto__", "craft constructor", "place wood north"]) {
    assert.doesNotThrow(() => Quest.execute(game, command));
  }
  game.position = [10000, 0, 1];
  assert.match(Quest.execute(game, "east"), /cannot go/);
  assert.deepEqual(game.position, [10000, 0, 1]);
});
