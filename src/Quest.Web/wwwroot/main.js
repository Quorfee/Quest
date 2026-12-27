import { dotnet } from './_framework/dotnet.js';

const bar = document.getElementById('progress');

try {
  const runtime = await dotnet
    .withModuleConfig({ onDownloadResourceProgress: (done, total) => { if (total) { bar.max = total; bar.value = done; } } })
    .create();
  const config = runtime.getConfig();
  runtime.getAssemblyExports(config.mainAssemblyName).then((exports) => {
    // A phone may drop a hidden tab without another word, so this is the moment to keep the game.
    document.addEventListener('visibilitychange', () => { if (document.hidden) exports.Quest.Web.Page.OnHidden(); });
  });
  await runtime.runMain(config.mainAssemblyName, []);
} catch (problem) {
  console.error(problem);
  bar.remove();
  document.getElementById('trouble').hidden = false;
}
