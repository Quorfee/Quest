(function () {
  "use strict";
  const output = document.getElementById("output");
  const command = document.getElementById("command");
  let state = Quest.create();

  function print(text) {
    const line = document.createElement("p");
    line.textContent = text;
    output.appendChild(line);
    output.scrollTop = output.scrollHeight;
  }

  function save() {
    const blob = new Blob([JSON.stringify(state, null, 2)], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = "quest-save.json";
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
    print("Game saved to a file.");
  }

  function start() {
    print("The last beacon has gone dark. Build a new beacon and carry it to the ancient altar, three steps east of where you begin. Type help to see what you can do.");
    print(Quest.describe(state));
  }

  document.getElementById("command-form").addEventListener("submit", (event) => {
    event.preventDefault();
    const text = command.value.trim();
    if (!text) return;
    print(`> ${text}`);
    if (text.toLowerCase().replace(/\s+/g, " ") === "save game") save();
    else print(Quest.execute(state, text));
    command.value = "";
    command.focus();
  });
  document.getElementById("save").addEventListener("click", save);
  document.getElementById("load").addEventListener("change", async (event) => {
    const input = event.target;
    const file = input.files[0];
    if (!file) return;
    try {
      if (file.size > 2000000) throw new Error("Save file is too large.");
      const loaded = Quest.load(await file.text());
      state = loaded;
      print("Game loaded.");
      print(Quest.describe(state));
    } catch (error) {
      print(`Could not load game: ${error.message}`);
    } finally {
      input.value = "";
    }
  });
  document.getElementById("new").addEventListener("click", () => {
    if (!confirm("Start a new game? Unsaved progress will be lost.")) return;
    state = Quest.create();
    output.textContent = "";
    start();
  });
  start();
})();
