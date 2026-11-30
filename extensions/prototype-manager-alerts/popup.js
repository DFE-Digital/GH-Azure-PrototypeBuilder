async function refreshStatus() {
  const local = await chrome.storage.local.get(["lastPollAt", "lastPollError", "lastAlertCount", "email"]);
  const status = document.getElementById("status");
  if (local.lastPollError) {
    status.textContent = `Last check failed: ${local.lastPollError}`;
    return;
  }

  status.textContent = local.lastPollAt
    ? `Last check ${new Date(local.lastPollAt).toLocaleString()}${local.email ? ` · ${local.email}` : ""} · ${local.lastAlertCount || 0} recent alerts`
    : "Not checked yet. Open Options to configure.";
}

document.getElementById("check").addEventListener("click", () => {
  chrome.runtime.sendMessage({ type: "poll-now" }, () => refreshStatus());
});

document.getElementById("options").addEventListener("click", (event) => {
  event.preventDefault();
  chrome.runtime.openOptionsPage();
});

refreshStatus();
