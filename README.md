# Giorgio

Desktop widgets for Windows 10 (2004 or newer) and Windows 11: clocks, text, lists, slideshows, a calendar and a Spotify player, in any SVG shape. The interface is in Polish.

## Build

Requires the .NET 10 SDK.

```
dotnet build Giorgio.csproj
```

## Google Calendar

The repository does not contain Google credentials. Without them the app works, but it cannot connect to Google Calendar.

To enable it, create an OAuth client of type "Desktop app" in Google Cloud with the Google Calendar API turned on, download its JSON file and save it as `Assets/google-client.json` before building. Git ignores that file.

## Licences

The bundled fonts come with their own licences, stored next to the font files.
