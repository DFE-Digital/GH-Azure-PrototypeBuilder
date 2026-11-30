const baseUrlInput = document.getElementById("baseUrl");
const tokenInput = document.getElementById("token");
const enabledInput = document.getElementById("enabled");
const statusEl = document.getElementById("status");

async function load() {
  const settings = await chrome.storage.sync.get(["baseUrl", "token", "enabled"]);
  baseUrlInput.value = settings.baseUrl || "http://localhost:5628";
  tokenInput.value = settings.token || "";
  enabledInput.checked = settings.enabled !== false;
}

document.getElementById("save").addEventListener("click", async () => {
  await chrome.storage.sync.set({
    baseUrl: baseUrlInput.value.trim().replace(/\/$/, ""),
    token: tokenInput.value.trim(),
    enabled: enabledInput.checked
  });
  statusEl.textContent = "Saved.";
  chrome.runtime.sendMessage({ type: "poll-now" });
});

document.getElementById("test").addEventListener("click", async () => {
  await chrome.storage.sync.set({
    baseUrl: baseUrlInput.value.trim().replace(/\/$/, ""),
    token: tokenInput.value.trim(),
    enabled: enabledInput.checked
  });
  statusEl.textContent = "Checking…";
  chrome.runtime.sendMessage({ type: "poll-now" }, async () => {
    const local = await chrome.storage.local.get(["lastPollError", "lastAlertCount", "email", "lastPollAt"]);
    if (local.lastPollError) {
      statusEl.textContent = `Check failed: ${local.lastPollError}`;
      return;
    }

    statusEl.textContent = `Connected${local.email ? ` as ${local.email}` : ""}. ${local.lastAlertCount || 0} recent alerts. Last poll ${local.lastPollAt || "just now"}.`;
  });
});

load();
