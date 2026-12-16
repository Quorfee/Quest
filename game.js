(function (root, factory) {
  const game = factory();
  if (typeof module === "object" && module.exports) module.exports = game;
  else root.Quest = game;
})(typeof globalThis === "object" ? globalThis : this, function () {
  "use strict";

  const directions = {
    north: [0, -1, 0], south: [0, 1, 0], east: [1, 0, 0],
    west: [-1, 0, 0], up: [0, 0, 1], down: [0, 0, -1]
  };
  const blocks = ["earth", "stone", "wood"];
  const items = [...blocks, "axe", "pickaxe", "beacon", "gold"];
  const recipes = { beacon: { wood: 2, stone: 2 }, axe: { wood: 2, stone: 1 }, pickaxe: { wood: 2, stone: 2 } };
  const limit = 10000;
  const key = (x, y, z) => `${x},${y},${z}`;
  const inside = (n) => Number.isSafeInteger(n) && Math.abs(n) <= limit;

  function create(seed = Math.floor(Math.random() * 0x100000000)) {
    return {
      version: 1, seed: seed >>> 0, position: [0, 0, 1],
      inventory: { axe: 1, pickaxe: 1 }, changes: {}, completed: false
    };
  }

  function blockAt(state, x, y, z) {
    const id = key(x, y, z);
    if (Object.hasOwn(state.changes, id)) return state.changes[id];
    if (z < 0) return "stone";
    if (z === 0) return "earth";
    if (z !== 1 || (y === 0 && (x === 0 || x === 2 || x === 3))) return null;
    if (x === 1 && y === 0) return "wood";
    let hash = state.seed ^ Math.imul(x, 374761393) ^ Math.imul(y, 668265263);
    hash = Math.imul(hash ^ (hash >>> 13), 1274126177);
    return ((hash ^ (hash >>> 16)) >>> 0) % 7 === 0 ? "wood" : null;
  }

  function target(state, direction) {
    const delta = Object.hasOwn(directions, direction) ? directions[direction] : null;
    if (!delta) return null;
    const result = state.position.map((n, i) => n + delta[i]);
    return result.every(inside) ? result : null;
  }

  function describe(state) {
    const [x, y, z] = state.position;
    const exits = Object.keys(directions).filter((d) => {
      const p = target(state, d);
      return p && !blockAt(state, ...p);
    });
    const location = x === 3 && y === 0 && z === 1
      ? "An ancient altar waits here, its beacon dark."
      : z > 0 ? "A silent, changing wilderness stretches around you."
        : "You stand within the earth, surrounded by old stone.";
    return `${location} Position: ${x}, ${y}, ${z}. Open: ${exits.join(", ") || "none"}.`;
  }

  function execute(state, input) {
    const words = String(input).trim().toLowerCase().split(/\s+/);
    const verb = words[0];
    if (!verb) return "";
    if (verb === "help") return "Commands: look [direction], north/south/east/west/up/down, go direction, inventory, hit tree with axe, mine direction, place material direction, craft item, use beacon, save game.";
    if (verb === "look") {
      if (words.length === 1) return describe(state);
      const p = target(state, words[1]);
      return p ? `To the ${words[1]}: ${blockAt(state, ...p) || "empty space"}.` : "Choose a direction: north, south, east, west, up or down.";
    }
    if (verb === "inventory" || verb === "i") return `Inventory: ${items.filter((i) => state.inventory[i]).map((i) => `${i}: ${state.inventory[i]}`).join(", ") || "empty"}. Recipes: beacon (2 wood, 2 stone), axe (2 wood, 1 stone), pickaxe (2 wood, 2 stone).`;
    if (Object.hasOwn(directions, verb) || verb === "go" || verb === "move") {
      const direction = Object.hasOwn(directions, verb) ? verb : words[1];
      const p = target(state, direction);
      if (!p) return "You cannot go that way.";
      if (blockAt(state, ...p)) return "A block is in the way.";
      state.position = p;
      return describe(state);
    }
    if (verb === "hit" && words.join(" ") === "hit tree with axe") {
      if (!state.inventory.axe) return "You need an axe.";
      const direction = Object.keys(directions).find((d) => {
        const p = target(state, d);
        return p && blockAt(state, ...p) === "wood";
      });
      if (!direction) return "There is no tree within reach.";
      return mine(state, direction, "wood");
    }
    if (verb === "mine" || verb === "dig") return mine(state, words[1]);
    if (verb === "place") {
      const material = words[1], p = target(state, words[2]);
      if (!blocks.includes(material) || !p) return "Use: place earth, stone or wood followed by a direction.";
      if (!state.inventory[material]) return `You have no ${material}.`;
      if (blockAt(state, ...p)) return "That space is occupied.";
      if (!Object.hasOwn(state.changes, key(...p)) && Object.keys(state.changes).length >= limit) return "This world has reached its edit limit.";
      state.inventory[material]--;
      state.changes[key(...p)] = material;
      return `You place ${material} ${words[2]}.`;
    }
    if (verb === "craft") {
      const recipe = recipes[words[1]];
      if (!recipe || !Object.hasOwn(recipes, words[1])) return "You can craft a beacon, axe or pickaxe.";
      if (Object.entries(recipe).some(([item, count]) => (state.inventory[item] || 0) < count)) return "You do not have the materials for that.";
      if ((state.inventory[words[1]] || 0) >= Number.MAX_SAFE_INTEGER) return "You cannot carry any more of that.";
      for (const [item, count] of Object.entries(recipe)) state.inventory[item] -= count;
      state.inventory[words[1]] = (state.inventory[words[1]] || 0) + 1;
      return `You craft a ${words[1]}.`;
    }
    if (verb === "use" && words[1] === "beacon") {
      if (!state.inventory.beacon) return "You need to craft a beacon first.";
      if (state.position.join(",") !== "3,0,1") return "The beacon belongs at the ancient altar, three steps east of the beginning.";
      if (state.completed) return "The beacon is already shining.";
      state.completed = true;
      return "You light the beacon. Across the wilderness, answering lights awaken. The world is yours to explore.";
    }
    if (verb === "save" && words[1] === "game") return "Use the Save game button to download your game.";
    return "I don't understand. Type help for commands.";
  }

  function mine(state, direction, expected) {
    const p = target(state, direction);
    if (!p) return "Choose a direction to mine.";
    const material = blockAt(state, ...p);
    if (!material || (expected && material !== expected)) return "There is nothing to mine there.";
    if (material === "stone" && !state.inventory.pickaxe) return "You need a pickaxe to mine stone.";
    if (material === "wood" && !state.inventory.axe) return "You need an axe to mine wood.";
    if ((state.inventory[material] || 0) >= Number.MAX_SAFE_INTEGER) return "You cannot carry any more of that.";
    if (!Object.hasOwn(state.changes, key(...p)) && Object.keys(state.changes).length >= limit) return "This world has reached its edit limit.";
    state.changes[key(...p)] = null;
    state.inventory[material] = (state.inventory[material] || 0) + 1;
    return `You collect ${material}.`;
  }

  function load(text) {
    if (typeof text !== "string" || text.length > 2000000) throw new Error("Save file is too large.");
    const data = JSON.parse(text);
    if (!data || data.version !== 1 || !Number.isInteger(data.seed) || data.seed < 0 || data.seed > 0xffffffff ||
        !Array.isArray(data.position) || data.position.length !== 3 || !data.position.every(inside) ||
        typeof data.completed !== "boolean" || !data.inventory || Array.isArray(data.inventory) || typeof data.inventory !== "object" ||
        !data.changes || Array.isArray(data.changes) || typeof data.changes !== "object") throw new Error("Invalid save file.");
    const inventory = {};
    for (const [item, count] of Object.entries(data.inventory)) {
      if (!items.includes(item) || !Number.isSafeInteger(count) || count < 0) throw new Error("Invalid inventory.");
      inventory[item] = count;
    }
    const changes = {};
    const entries = Object.entries(data.changes);
    if (entries.length > limit) throw new Error("Too many world edits.");
    for (const [id, material] of entries) {
      const coordinates = id.split(",").map(Number);
      if (coordinates.length !== 3 || !coordinates.every(inside) || key(...coordinates) !== id || (material !== null && !blocks.includes(material))) throw new Error("Invalid world edit.");
      changes[id] = material;
    }
    const state = { version: 1, seed: data.seed, position: data.position.slice(), inventory, changes, completed: data.completed };
    if (blockAt(state, ...state.position)) throw new Error("The player is inside a block.");
    return state;
  }

  return { create, blockAt, describe, execute, load };
});
