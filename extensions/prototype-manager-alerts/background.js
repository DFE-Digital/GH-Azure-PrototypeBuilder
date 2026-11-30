const ALARM_NAME = "prototype-manager-alerts-poll";
const DEFAULT_POLL_MINUTES = 1;
const NOTIFICATION_ICON =
  "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

chrome.runtime.onInstalled.addListener(async () => {
  await chrome.alarms.create(ALARM_NAME, { periodInMinutes: DEFAULT_POLL_MINUTES });
  await pollAlerts({ notifyOnFirstRun: false });
});

chrome.alarms.onAlarm.addListener(async (alarm) => {
  if (alarm.name === ALARM_NAME) {
    await pollAlerts({ notifyOnFirstRun: true });
  }
});

chrome.notifications.onClicked.addListener(async (notificationId) => {
  const stored = await chrome.storage.local.get(["notificationTargets", "baseUrl"]);
  const targets = stored.notificationTargets || {};
  const target = targets[notificationId];
  if (!target) {
    return;
  }

  const url = target.startsWith("http")
    ? target
    : `${String(stored.baseUrl || "").replace(/\/$/, "")}${target}`;

  await chrome.tabs.create({ url });
  await chrome.notifications.clear(notificationId);
});

async function pollAlerts({ notifyOnFirstRun }) {
  const settings = await chrome.storage.sync.get(["baseUrl", "token", "enabled"]);
  if (settings.enabled === false) {
    return;
  }

  const baseUrl = String(settings.baseUrl || "").trim().replace(/\/$/, "");
  const token = String(settings.token || "").trim();
  if (!baseUrl || !token) {
    return;
  }

  let feed;
  try {
    const response = await fetch(`${baseUrl}/api/browser-alerts?token=${encodeURIComponent(token)}`, {
      headers: { Accept: "application/json" },
      cache: "no-store"
    });

    if (!response.ok) {
      await chrome.storage.local.set({
        lastPollAt: new Date().toISOString(),
        lastPollError: `HTTP ${response.status}`
      });
      return;
    }

    feed = await response.json();
  } catch (error) {
    await chrome.storage.local.set({
      lastPollAt: new Date().toISOString(),
      lastPollError: error instanceof Error ? error.message : "Request failed"
    });
    return;
  }

  const local = await chrome.storage.local.get(["seenAlertIds", "seeded"]);
  const seen = new Set(local.seenAlertIds || []);
  const seeded = Boolean(local.seeded);
  const alerts = Array.isArray(feed?.alerts) ? feed.alerts : [];
  const notificationTargets = {};

  for (const alert of alerts) {
    const id = String(alert.id || "");
    if (!id) {
      continue;
    }

    if (!seen.has(id) && seeded && notifyOnFirstRun) {
      const notificationId = `pm-${id}`;
      notificationTargets[notificationId] = alert.path || `/prototypes/${alert.prototypeId}`;
      await chrome.notifications.create(notificationId, {
        type: "basic",
        iconUrl: NOTIFICATION_ICON,
        title: alert.title || "Prototype Manager",
        message: alert.body || "Deployment update",
        priority: String(alert.kind || "").includes("failed") ? 2 : 0
      });
    }

    seen.add(id);
  }

  // Keep storage bounded.
  const seenAlertIds = [...seen].slice(-200);

  await chrome.storage.local.set({
    seenAlertIds,
    seeded: true,
    notificationTargets: {
      ...(local.notificationTargets || {}),
      ...notificationTargets
    },
    lastPollAt: new Date().toISOString(),
    lastPollError: "",
    lastAlertCount: alerts.length,
    email: feed?.email || ""
  });
}

chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (message?.type === "poll-now") {
    pollAlerts({ notifyOnFirstRun: true }).then(() => sendResponse({ ok: true }));
    return true;
  }

  return false;
});
