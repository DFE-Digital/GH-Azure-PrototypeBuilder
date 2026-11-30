# Prototype Manager alerts (Chrome / Edge)

Desktop notifications when provisioning or deployment jobs complete or fail.

## Install (unpacked)

1. In Prototype Manager open **Account → Browser notifications** (`/Account/BrowserNotifications`) and create a token.
2. Chrome: open `chrome://extensions`  
   Edge: open `edge://extensions`
3. Enable **Developer mode** → **Load unpacked** → select this folder.
4. Open the extension **Options**, paste your Prototype Manager URL and token, then **Save**.

The background worker polls `/api/browser-alerts` about once a minute.
