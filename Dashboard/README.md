# Therapist web dashboard

The web version of the in-headset control panel. The therapist runs the session from a PC browser
while the patient wears the Quest. The two talk through Firebase Realtime Database, so they don't
need to be on the same network, only online.

```
Therapist browser  ──commands──▶  Firebase  ──stream──▶  Quest app (FirebaseRelay)
                   ◀──state, log, heartbeat──          ◀──
```

- **Clinic link (recommended for clients):** each client build carries a clinic ID, and you send
  the client a link such as `https://therapist-c5de1.web.app/?clinic=Vzq4pRljr5v1p99m`. When they
  open it, the page finds their headset as soon as the app is running and connects by itself, so
  nobody types a code. If several of the clinic's headsets are on, the page lists them to choose
  from. See [Sending a build to a client](#sending-a-build-to-a-client).
- Each headset also has a 6-character **code**, made the first time the app runs and kept after
  that. It is shown at the bottom of the in-headset panel (left controller **menu** button), and the
  plain dashboard link (without `?clinic=`) can connect with it.
- The dashboard only enables the buttons the headset will accept right now. For example, "Show car"
  works only in the exposure environment.
- **Emergency return** (or the **Esc** key) works at any time.
- If the headset sleeps or drops off Wi-Fi, the dashboard shows *Headset offline* within 10 seconds.
  Commands more than 15 seconds old are dropped, so a button pressed while the headset was asleep
  won't run later.
- Each app start begins a new session and clears the previous log.

## One-time Firebase setup (about 10 minutes)

1. Go to <https://console.firebase.google.com>, click **Create a project** and give it a name.
   You can turn Google Analytics off.
2. **Build → Authentication → Get started → Sign-in method → Anonymous → Enable → Save.**
3. **Build → Realtime Database → Create database.** Pick the location nearest to you and choose
   **Start in locked mode**. The rules in this folder replace the locked rules when you deploy.
   Copy the database URL shown at the top of the Data tab, for example
   `https://my-project-default-rtdb.europe-west1.firebasedatabase.app`.
4. **Project settings** (gear icon) → **General → Your apps →** the web icon `</>`. Register an app
   called "Dashboard" (skip the hosting checkbox), then copy the `apiKey` from the snippet it shows.
5. Put the two values into:
   - `Dashboard/public/config.js` (`databaseURL`, `apiKey`)
   - Unity: in the **Session** scene, select **Session → Web Dashboard Relay** and fill in
     **Database Url** and **Api Key**.
6. Deploy the dashboard and the security rules. You need Node.js, which is already installed:

   ```bash
   npm install -g firebase-tools
   ```
   ```bash
   firebase login
   ```
   ```bash
   cd Dashboard && firebase use --add
   ```
   ```bash
   firebase deploy
   ```

   The dashboard is then at `https://<your-project-id>.web.app`. Bookmark it on the therapist's PC.

Rebuild the Quest app after step 5 so the build has the Firebase settings.

## Sending a build to a client

1. In Unity, open the **Session** scene and select **Session → Web Dashboard Relay**.
2. Right-click the **Firebase Relay** component header and choose **New clinic link (copies it)**.
   This creates a new clinic ID and copies the client's dashboard link to the clipboard. To reuse an
   existing client's ID, paste it into **Clinic Id**, then choose **Copy dashboard link**.
3. Save the scene, then build the APK.
4. Send the client the APK and the link. They install the APK, start the app on the Quest, and open
   the link on their PC. That's all they need to do.

Treat the link like a key. Anyone who has it can control that clinic's headsets while they're on.
To shut out an old link, make a new clinic link and send the client a new build.

## Running a session

1. Start the app on the Quest.
2. The first time only: put the headset on, press the left **menu** button and read the code from
   the bottom of the panel (*Web dashboard code ABC123 · Online*).
3. Open the dashboard, type the code and click **Connect**. When the dot turns green, the headset is
   live.

## Privacy

Firebase stores only session commands, the scene state and the session log (for example "Distance
set to 10 m"), never names or notes. The log stays in Firebase until that headset next starts the
app. Anyone signed in can read a session only if they know its code, and only the headset that
created a code can write its state. If you need HIPAA or GDPR compliance, check Firebase's terms
for your region before using this with real patients.

## Testing without Firebase

`dev/mock-firebase.mjs` is a small local stand-in for Firebase:

```bash
node Dashboard/dev/mock-firebase.mjs
```

Then open <http://localhost:9000>. In Unity, set **Web Dashboard Relay → Mock Server** to
`http://localhost:9000` and press Play. If Unity logs *Insecure connection not allowed*, set
**Player Settings → Other Settings → Allow downloads over HTTP** to *Allowed in development builds*.
Clear **Mock Server** again before you build.
