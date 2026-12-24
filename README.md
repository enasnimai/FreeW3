# FreeW3

*Free privacy browser for Windows, from Basic to Pro. The program and this documentation are in Dutch.*

FreeW3 is een gratis privacybrowser voor Windows 10 en 11, gebouwd op Microsoft Edge WebView2. In **Basic** is het een rustige browser. In **Pro** zie en bepaal je wat er over het net gaat.

> **Dit is een hobbyproject in testfase.** Niemand heeft de beveiliging onafhankelijk nagekeken. Bewaar er niets in waarvan je geen andere kopie hebt, en vertrouw er niet op als je veiligheid ervan afhangt.

## Wat zit erin
- **Adblocker**, bescherming tegen trackers en cookies van derden, en een privémodus
- **VPN voor alleen deze browser**, met WireGuard of een proxy. Valt hij weg, dan stopt het verkeer.
- **Firewall** per site, soort en poort, die websites weghoudt van je thuisnetwerk
- **Versleutelde downloads** en een **slot** met wachtwoord, USB-sleutel en herstelcode
- **18 netwerktools**, een **SSH-terminal**, een pdf-bewerker, torrents en IRC
- LibreOffice en VLC voeg je zelf toe
- **Help** met uitleg bij elk onderdeel (F1)

Wat er per versie veranderde, staat in [CHANGELOG.md](CHANGELOG.md).

## Beperkingen
- De motor is van Microsoft. Die vraagt met SmartScreen na of adressen gevaarlijk zijn; dat kun je uitzetten.
- FreeW3 maakt je niet anoniem. Sites kunnen je browser nog herkennen.
- De firewall ziet niet elke verbinding: WebSockets naar andere sites en verkeer uit sommige achtergrondscripts ontbreken.
- Je virusscanner kan niet in de versleutelde downloads kijken. Hij controleert een bestand pas als je het exporteert.
- Niets beschermt je op een pc die al besmet is terwijl FreeW3 open staat.
- De installatie is niet digitaal ondertekend. Windows kan daarom waarschuwen.

## Een fout of lek gevonden?
Meld een fout bij [Issues](../../issues). Zet er geen wachtwoorden, adressen of logbestanden met persoonlijke gegevens in. Een beveiligingslek meld je beter niet openbaar; zie [SECURITY.md](SECURITY.md).

## Zelf bouwen
Nodig: Windows, de .NET 10 SDK en voor de MSI WiX Toolset 5.0.2.

```powershell
dotnet run --project .\TransparentBrowser.Tests\TransparentBrowser.Tests.csproj   # tests
dotnet run --project .\TransparentBrowser\TransparentBrowser.csproj               # starten
```

Elke wijziging op `main` test en bouwt de MSI via GitHub Actions. Op takken die met `test/` beginnen, bedient een script het echte programma op Windows. De mappen heten nog TransparentBrowser, naar de oude naam van het project.

## Licentie
FreeW3 valt onder de [GNU General Public License v3.0](LICENSE). De licenties van gebruikte onderdelen staan in [LICENTIES-VAN-ANDEREN.txt](LICENTIES-VAN-ANDEREN.txt). FreeW3 is niet verbonden met Microsoft of Anthropic.
