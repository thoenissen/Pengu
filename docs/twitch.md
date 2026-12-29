# Twitch application

Pengu needs the client ID and the client secret of a Twitch application to receive the events of the observed channels. No streamer has to authorize the application, and Twitch needs no access to Pengu.

Create one application per installation. Twitch does not allow sharing a client ID, and an application has at most five conduits, of which every installation uses one.

## Create the application

1. Sign in to the [Twitch developer console](https://dev.twitch.tv/console) with any Twitch account. The account needs two-factor authentication.
2. Open *Applications* and select *Register Your Application*.
3. Fill in the form:
   - **Name**: any name that is not taken yet.
   - **OAuth Redirect URLs**: `http://localhost`. The form requires an address, but Pengu does not use it.
   - **Category**: for example *Chat Bot*.
   - **Client Type**: *Confidential*. Only this type has a client secret.
4. Create the application and select *Manage*.
5. Copy the **Client ID**, select *New Secret* and copy the **Client Secret**. Twitch shows the secret only once; a new one makes the previous one invalid.

## Enter the credentials

Enter both values on the *Settings* page of the web interface. Pengu checks them on every save and stores them in any case. The page shows one of these results:

| Result | Meaning |
|---|---|
| Twitch accepted the credentials. | The connection follows within seconds |
| Twitch rejected the credentials. | The client ID or the client secret is wrong, or the secret was replaced |
| The credentials could not be checked | Twitch did not answer. The credentials are stored, and Pengu keeps trying to connect |

The secret is stored encrypted and never shown again. When it cannot be decrypted anymore, for example because the database was restored only partially, it counts as not set and has to be entered again.

## State of the connection

The *Overview* page shows the state:

| State | Meaning |
|---|---|
| Not configured | The client ID or the client secret is missing |
| Credentials rejected | Twitch does not accept the credentials. Pengu tries again every two minutes and immediately after saving |
| Connecting | The connection is being established |
| Connected | Events are received |
| Disconnected | The connection failed or was lost. Pengu tries again with increasing delays of at most two minutes; the log contains the reason |

Streams that start or end during an interruption are recorded afterwards. Twitch does not tell when a stream ended meanwhile, so such an end has no time.
