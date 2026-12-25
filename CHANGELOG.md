# Wijzigingen

## 0.21.0
**Dit is beta v1.**

- Tools die je naar de balk sleept, blijven ook in Basic staan.
- Knop **Reset**, links van Update: wist cookies, cache en opgeslagen gegevens van de open site en laadt ze opnieuw. Andere sites blijven zoals ze zijn.
- **Reclame blokkeren** in het rechtermuismenu: alleen dit, de hele groep, of alles van die adverteerder. Ongedaan maken kan bij de knop Adblock.
- **Video opslaan** in het rechtermuismenu, voor gewone bestanden en open streams. De video komt rechtstreeks versleuteld in Bestanden. Beveiligde video's en live-uitzendingen kunnen niet.
- **Wachtwoordkluis** met een sleutelknop om in te vullen en te bewaren, en vergelijken met Chrome en Edge in twee richtingen.
- **Torrents** uitgebreid: wachtrij, limieten, tijdplan, bestanden kiezen, delen tot een doel, trackers, bronnen, grafiek, RSS, blokkeerlijst en zelf torrents maken.
- **Toestellen in je netwerk:** rechtsklik op een toestel voor SSH, extern bureaublad, de webpagina, een poorttest of Wake-on-LAN.
- **Privacy uitzetten** sluit alle tabbladen en vensters van de privésessie en wist hun geschiedenis. Wat ervoor open was, komt terug.
- Office-bestanden uit de container worden niet meer leesbaar op schijf gezet om ze te bewerken.

## 0.20.0
- **Back-up:** instellingen, favorieten, regels, geschiedenis, SSH-servers, extensies en bestanden in één versleuteld bestand, met een eigen wachtwoord. FreeW3 leest elke back-up na. Terugzetten kan ook op een andere pc.
- **Zelf bijwerken:** FreeW3 zoekt elke dag naar een nieuwe versie en installeert ze als je op Update klikt. Alleen versies met de juiste handtekening worden aanvaard.

## 0.19.1
- Eigen achtergrond op de startpagina, licentie (GPL-3.0) en de licenties van alle onderdelen in de installatie.

## 0.19
- **Cookies en Firewall** staan alleen nog in Pro op de knoppenbalk. In Basic blijven ze gewoon werken met wat je instelde.
- **Firewall in detail:** kies zelf wat geweigerd wordt: thuisnetwerk, zonder HTTPS, sites buiten je lijst, en van andere sites apart scripts, kaders, gegevens, beelden, opmaak, lettertypes, media en de rest. Wijk je af van Normaal, Streng of Slot, dan heet de stand Eigen.
- **Regels in detail:** per site, doel, soort en poort, blijvend of tot je FreeW3 sluit. De nauwkeurigste regel wint. "Alles toestaan" opent nooit je thuisnetwerk. Exporteren en importeren kan.
- **SSH-terminal** (achter de knop met de vierkantjes): werken op een server zoals met PuTTY, met wachtwoord of sleutel (OpenSSH, PEM, .ppk), bewaarde servers en controle van de vingerafdruk. Wachtwoorden worden nooit bewaard, sleutels versleuteld. Met [SSH.NET](https://github.com/sshnet/SSH.NET) en [xterm.js](https://github.com/xtermjs/xterm.js) (MIT).
- **about:config:** typ het in de adresbalk voor alle instellingen op naam, met zoeken, standaardwaarde en alleen gewijzigd. Onder `motor.` staan schakelaars van de browsermotor. Er is een vaste lijst; vrije opdrachtregels zouden de VPN of de beveiliging kunnen omzeilen.
- **Help (F1):** handleiding, veelgestelde vragen en een uitleg bij elke tool, doorzoekbaar en zonder internet. De knop Uitleg in een tool opent meteen de juiste uitleg.
- **Wachtwoordsleutels van Windows** kun je uitzetten bij Instellingen, Websites. Sites vragen dan je gewone wachtwoord.
- De titel en ondertitel op de startpagina liggen vast.

## 0.18
- **VLC** voeg je toe bij Onderdelen. Het speelt in een tabblad wat de browser niet kent. VLC draait in een apart proces, en de inhoud komt niet leesbaar op schijf.
- **Torrents** in een tabblad, met magneetlinks en torrent-bestanden. Standaard alleen met de VPN aan; valt die weg, dan stopt alles. Onvolledige bestanden staan versleuteld op schijf; wat klaar is, gaat naar Bestanden en wordt niet verder gedeeld. FreeW3 luistert niet op een poort. Met de VPN aan werken UDP-trackers en DHT niet, dus soms duurt bronnen vinden langer.
- **IRC** in een tabblad, met kanalen, privégesprekken en een versleutelde verbinding, ook door de VPN. Gesprekken en wachtwoord worden niet bewaard.

## 0.17
- **Container:** downloads blijven binnen FreeW3, elk met een eigen sleutel versleuteld (AES-256). Je vindt ze bij Bestanden (Ctrl+J). Op je pc komen ze pas met Exporteren, met het merkteken "van internet". Uitzetten kan bij Instellingen.
  - Tijdens het downloaden staat het bestand even onversleuteld in de map van FreeW3, en ook zolang je het in LibreOffice bewerkt.
  - Bestanden openen in FreeW3 zelf, niet in de standaard-apps van Windows. Die kun je bij Instellingen toestaan, met een duidelijke waarschuwing. Programma's en scripts start FreeW3 nooit.
- **Editor** voor scripts en tekst (Monaco, uit Visual Studio Code): zoeken en vervangen, versies vergelijken, en Vraag Claude. Uitvoeren kan niet.
- **Beelden** bekijken, draaien, bijsnijden, verkleinen en omzetten; **video en muziek** afspelen; in een **zip** kijken en er bestanden uit openen.
- **Slot:** wachtwoord, USB-sleutel, beide, of een pin. Met een slot is alles wat FreeW3 bewaart versleuteld. Cookies en aanmeldingen beheert de motor; die worden versleuteld zodra je sluit. Na een crash gebeurt dat pas bij de volgende keer sluiten.
  - De sleutel is gekoppeld aan de TPM-chip van je pc, of zonder TPM aan het nummer van het moederbord.
  - Je krijgt één keer een herstelcode. Gebruik je ze, dan maak je meteen een nieuwe sleutel en code, en vervallen de oude. Er is geen achterdeur.
  - FreeW3 gaat op slot als je de USB-sleutel uittrekt, na een kwartier zonder toetsenbord of muis, of met Ctrl+Shift+L.
  - Het slot beschermt niet tegen een pc die al besmet is terwijl FreeW3 open staat.

## 0.16
- **Pdf bewerken** in een tabblad: markeren, tekenen, tekst, beelden, handtekening, formulieren invullen, pagina's draaien, verplaatsen, verwijderen, exporteren en pdf's samenvoegen. De eerste keer kies je waar het bestand komt. Bestaande tekst herschrijven kan niet.
- **Ctrl+O** opent bestanden van je pc. Bij een pdf op het web staat een knop Bewerken.
- **LibreOffice** voeg je toe met een knop in Instellingen. Het komt van The Document Foundation, wordt gecontroleerd en staat alleen in de map van FreeW3. Word, Excel, PowerPoint en OpenDocument bekijk je in een tabblad; bewerken gebeurt in een venster van LibreOffice en het tabblad volgt na elke keer bewaren.
- **Erase ME!** in Instellingen verwijdert het programma en al je gegevens: mappen, geschiedenis, cache, registersleutels, logboek, opstarttaak en snelkoppelingen. Je typt eerst een zin over.
- Gedownloade bestanden gaan alleen weg als je dat aanvinkt. FreeW3 kent enkel wat je vanaf 0.16 downloadde, en niet wat je met Privacy aan downloadde.
- Wat Windows zelf bijhoudt, blijft: regels over de installatie, herstelpunten en back-ups.

## 0.15
- Op de startpagina: "We keep the web where it belongs: online."
- FreeW3 staat bij de standaard-apps van Windows, voor http, https, .htm, .html, .xhtml, .svg en .pdf. Kies hem via Instellingen → Standaardbrowser kiezen; Windows laat een programma dat niet zelf instellen.
- Links en bestanden uit andere programma's openen als tabblad in het venster dat al open is. FreeW3 draait per gebruiker maar één keer.
- Logboek: een bestand per dag in de map `logs`, 14 dagen lang, en in de Logboeken van Windows (eigen logboek FreeW3, onder Logboeken Toepassingen en Services). Start, stop, crashes, updates, VPN en fouten.
- In het logboek staan geen bezochte adressen; bij een laadfout staat alleen de naam van de site in het bestand, niet in Windows. Met Privacy aan wordt niets geschreven.

## 0.14
- **Favorieten beheren** (Ctrl+Shift+O, of via het menu Favorieten): naam, adres en map wijzigen, volgorde, sorteren, zoeken en verwijderen. Elke wijziging kun je ongedaan maken.
- **Mappen**, ook in elkaar: typ bijvoorbeeld Werk/Linux als map. Overnemen uit Edge en Chrome behoudt nu de mappen.
- **Favorietenbalk** (Ctrl+Shift+B): mappen en losse favorieten onder de knoppen. Middelklik of Ctrl+klik opent een nieuw tabblad, rechtsklik geeft meer. Wat niet past, staat onder ».
- **Importeren en exporteren** als bladwijzerbestand (HTML), dat Edge, Chrome en Firefox ook gebruiken.

## 0.13
- **Firewall** met een schuif naast de knoppen. Ze geldt alleen voor deze browser, niet voor andere programma's.
  - **Normaal** (standaard): websites kunnen niet bij toestellen in je thuisnetwerk of programma's op je pc. Zelf je router openen kan gewoon.
  - **Streng:** ook scripts, ingebedde kaders en gegevens van andere sites worden geweigerd, en pagina's zonder HTTPS. Beelden en opmaak blijven werken; domeinen van hetzelfde bedrijf tellen als één site.
  - **Slot:** alleen sites op je lijst gaan open.
  - Klik op Firewall voor wat er geweigerd is en voor eigen regels. In Pro kan het ook met een rechtsklik op een regel in Verkeer.
  - Open verbindingen (WebSockets) naar je thuisnetwerk worden in de pagina zelf geweigerd. Open verbindingen naar andere sites en die van een worker ziet de firewall niet, ook niet in Streng of Slot.
  - Ook niet te zien: WebRTC, verkeer van de motor zelf, doorverwijzingen van onderdelen van een pagina, en een gewone naam die naar een lokaal adres wijst.
- **Verkeer filteren** in het Pro-paneel op tekst (een min sluit uit), soort en alleen deze site.
- **Exporteren:** Verkeer naar CSV of JSON, precies wat je gefilterd of geselecteerd hebt; Headers en DNS naar een tekstbestand. Geheimen blijven gemaskeerd.
- **Losse vensters terug:** sleep het venster aan zijn titelbalk op de tabbladen, of klik op Vensters terug.

## 0.12
- **Cookies** (knop naast Privacy): elke site met het aantal cookies, waarvoor ze waarschijnlijk dienen en tot wanneer ze blijven. Klik op een site voor de cookies zelf. Waarden blijven verborgen tot je ze opvraagt.
  - **Wissen** neemt ook de andere opgeslagen gegevens van die site mee (localStorage, IndexedDB, service workers en cache storage).
  - **Beschermen** houdt je aangemeld: beschermde sites blijven staan bij Alles wissen en bij het wissen na het sluiten.
  - **Derden toestaan** laat cookies van andere sites toe, alleen op de gekozen site. De motor herstart daarvoor even.
  - **Bij het sluiten alles wissen, behalve beschermde sites** staat standaard uit. Valt de browser of Windows plots uit, dan gebeurt dat wissen niet.
- De **foto van het bergmeer** is weer de standaardachtergrond van de startpagina. De donkere staat bij Aanpassen als FreeW3 donker.

## 0.11
- **Nieuwe naam, nieuw pictogram, donker uiterlijk** met cyaan. Bij Instellingen kies je ook licht of zoals Windows. De MSI vervangt een geïnstalleerde Transparent Browser; je instellingen, favorieten, geschiedenis en aanmeldingen blijven staan (in de bestaande gegevensmap).
- **Basic | Pro** naast de adresbalk vervangt de knop Expert. Basic toont alleen Adblock, VPN, Privacy en Update. Pro voegt Stap voor stap, Netwerk, Tools en het paneel toe. De browser onthoudt je keuze.
- **Pro-paneel** met vier onderdelen, vast of in een eigen venster:
  - **Claude AI:** claude.ai naast de pagina, met je eigen account. Vat pagina samen, Leg broncode uit en Hoe veilig zetten een vraag klaar; versturen doe je zelf. Vragen uit Tools, Verkeer en Stap voor stap komen ook hier. Zolang je niet klikt, wordt claude.ai niet geladen.
  - **Headers:** wat de server antwoordt, met uitleg over de beveiliging, en de TLS-versie en het certificaat.
  - **DNS:** adressen, naamservers, mailservers en certificaatregels van de site. Met de VPN aan wordt er niets opgezocht, want dat zou buiten de VPN om gaan.
  - **Verkeer:** het vroegere netwerkpaneel.
- **ICT-basics:** een strook boven de pagina legt telkens iets anders uit met cijfers van die site. Bij een site zonder HTTPS waarschuwt ze altijd. Meer uitleg opent een eigen pagina; het kruisje verbergt de strook.
- **Cookies van derden** worden standaard geblokkeerd, ook buiten de privémodus. Werkt een aanmelding niet, laat ze dan toe voor die site met de knop Cookies (sinds 0.12), of overal bij Instellingen.
- **Over FreeW3:** klik op FW3_ links van de tabbladen.

## 0.10
- **Expert leest eerst mee.** Alle verzoeken gaan door en staan in detail in het netwerkpaneel: antwoord, soort, grootte, server, land en provider. Klik op een regel voor de verstuurde headers (gemaskeerd).
- **Stap voor stap:** met deze knop, die verschijnt zodra Expert aan staat, wacht elk verzoek tot je het toestaat, aanpast of blokkeert. **Verder zonder stappen** in dat venster laat alles weer door.
- **Geschiedenis** (klok naast Favorieten, of Ctrl+H): websites, tools met hun resultaat, Expertsessies met alle verzoeken, en de onthouden keuzes. Zoeken, opnieuw openen, per regel of per periode wissen, en kiezen wat en hoelang er bewaard wordt.
  - Met Privacy aan bestaat de geschiedenis alleen tot je de browser sluit. Anders staat ze versleuteld op schijf, leesbaar met jouw Windows-account. Het hulpmiddel Gelekt wachtwoord komt er nooit in.
  - Verwijder je een website, dan wist de browser ook de hele lijst die de motor zelf bijhoudt.
- **Tabblad losmaken:** sleep het uit de balk en het wordt een eigen venster, bijvoorbeeld voor je tweede scherm. **Terug als tabblad** zet het terug. Binnen de balk slepen verandert de volgorde.
- **Startpagina aanpassen:** met de knop **Aanpassen** op de pagina zelf kies je een achtergrond of eigen afbeelding, titel, ondertitel en wat er getoond wordt. In Instellingen kies je een andere site als startpagina.
- **Privacy staat standaard uit.** Bij de overstap naar 0.10 gaat ze eenmalig uit; daarna blijft je eigen keuze staan. Cookies en geschiedenis blijven dan bewaard.
- **Voorstel van Claude:** kopieerde je een regel, dan verschijnt in Tools een knop om ze te openen. Het invulvak is weg.
- **Overnemen uit Chrome**, net als uit Edge: favorieten, downloadmap, taal, zoom en extensies. Wachtwoorden en cookies niet.

## 0.9
- **Vraag Claude in de tools:** zet een resultaat klaar in een chat op claude.ai, met uitleg en hoogstens drie volgende stappen als antwoord. Versturen doe je zelf. Het volgende resultaat gaat naar dezelfde chat.
- **Maskeren** staat telkens aan: lokale IP-adressen, MAC-adressen, namen van eigen toestellen en wifi, en je publieke adres in de lektest worden plaatshouders zoals [IP-1]. Namen van gewone sites en programma's blijven zichtbaar. Kijk de tekst na voor je verstuurt.
- **Voorstel van Claude openen:** kopieer de regel, bijvoorbeeld `ping host=[IP-1]`, en open Tools. De browser vult het echte adres in; starten doe je zelf. Plaatshouders gelden tot je de browser sluit.
- **Tools openen in een tabblad**, niet meer in een los venster. Ze blijven doorlopen terwijl je verder surft, ook als je de VPN of Privacy omschakelt (webdiensten stoppen dan even).
- **Update** (vroeger Motor) staat helemaal rechts op de werkbalk.
- **VPN:** een klik op de knop toont de toestand, aan of uit, en de instellingen. Het tandwiel is van de werkbalk weg.

## 0.8
- **Tools:** 18 netwerkhulpmiddelen onder één knop. Sleep er een naar de werkbalk voor een snelkoppeling, sleep ze eraf om ze te verwijderen (of rechtsklik).
  - Eigen pc en netwerk: ping met grafiek, traceroute, DNS-opzoeking bij verschillende servers, poorttest, toestellen in je netwerk, open verbindingen, Wake-on-LAN, subnetcalculator, wifi in de buurt en snelheid met iperf3 (TCP, als klant of server).
  - Sites: certificaat en TLS, HTTP-headers en redirects, Whois, netwerk achter een IP, land en provider, beveiligingsscore.
  - Privacy: lektest en gelekt wachtwoord.
- **Land en provider** staan in de Expertmodus onder elk verzoek. Opzoeken gebeurt op je pc, met een lijst die maandelijks bij DB-IP opgehaald wordt. Uitzetten kan bij Tools → Land en provider.
- **Met de VPN aan** gaan webdiensten door de VPN. Ping, traceroute, DNS-opzoeking, poorttest en de andere rechtstreekse hulpmiddelen kunnen dat niet; het venster waarschuwt dan.
- Gebruik de poorttest en het zoeken naar toestellen alleen op je eigen netwerk of met toestemming.

Gebruikte diensten: [IP Geolocation by DB-IP](https://db-ip.com) (CC BY 4.0), RIPEstat van RIPE NCC, rdap.org, Whois van de domeinbeheerders, Have I Been Pwned (Pwned Passwords), MDN HTTP Observatory, ipify, ip-api.com (alleen voor niet-commercieel gebruik) en de STUN-server van Cloudflare.

## 0.7
- **Tabbladen:** + of Ctrl+T opent, × of Ctrl+W of de middelste muisknop sluit, Ctrl+Tab en Ctrl+1 tot Ctrl+9 wisselen. Het laatste tabblad sluiten sluit de browser. Bij omschakelen van VPN of Privacy gaan dezelfde adressen weer open; na het afsluiten niet.
- **Popups en links voor een nieuw venster** openen als tabblad en blijven gecontroleerd. De band met de openende pagina blijft bestaan, wat aanmeldvensters nodig hebben.
- **Vraag Claude** opent een nieuwe chat op claude.ai in een tabblad en vult de vraag in, met gemaskeerde gegevens. Versturen doe je zelf met Enter. Je moet er aangemeld zijn; in de privémodus geldt die aanmelding tot je de browser sluit. Lukt invullen niet, dan staat de vraag op het klembord. De API-sleutel is niet meer nodig.
  - In de Expertmodus vraagt dit ene tabblad geen toestemming zolang het op claude.ai staat; de verzoeken staan wel in het netwerkpaneel.
- **Het venster van de Expertmodus** blokkeert de rest van de browser niet meer. Met **Er wacht een verzoek** haal je het terug.

## 0.6
- **Startpagina** ingebouwd in het programma, zonder netwerkverkeer: zoeken, zoekmachine wisselen, snelle links (met + toevoegen, met × verwijderen) en de privacyknoppen.
- **Zoeken** kan ook in de adresbalk. Bij de eerste zoekopdracht kies je een zoekmachine; wisselen kan altijd naast de adresbalk of op de startpagina. Zoeksuggesties sturen wat je typt naar die zoekmachine en kunnen uit in Instellingen.
- **Strikt heet nu Expert.** Het netwerkpaneel is alleen in de Expertmodus zichtbaar.
- **Expert uitzetten vanuit het venster:** laat dit verzoek en alle wachtende verzoeken door en stopt met vragen.
- **Instellingen** (tandwiel naast Favorieten): de instellingen die Edge ook kent, zoals JavaScript, SmartScreen, invullen, zoom, taal en downloadmap. **Overnemen uit Edge** leest favorieten en voorkeuren. Wachtwoorden en cookies worden niet gelezen, en adblock, VPN, privacy, Expertmodus en startpagina blijven ongemoeid.
- **Extensies** uit de Edge-winkel: open de pagina van een extensie en klik op **Deze extensie installeren**. Overnemen uit Edge of uit een map kan ook. De handtekening van een winkelpakket wordt gecontroleerd.
  - In de echte privémodus draaien extensies niet. Met de optie **Ook in de privémodus gebruiken** werkt de browser met een apart profiel dat bij het sluiten en bij het starten gewist wordt.
  - Er is geen extensiebalk: **Openen** toont de pagina van een extensie in een tabblad. Extensies worden niet vanzelf bijgewerkt; opnieuw installeren haalt de nieuwste versie.
  - Achtergrondverkeer van een extensie verschijnt niet altijd in het netwerkpaneel.
- **Vraag Claude:** uitleg en advies over geselecteerde regels of over een verzoek in de Expertmodus (werkt sinds 0.7 anders).

## 0.5
- **Verzoeken aanpassen:** zet in het venster van de Expertmodus **Aanpassen** aan. Je ziet dan de echte waarden en kunt adres, methode, headers en inhoud wijzigen. Wat je goedkeurt, wordt zo verstuurd; het staat als EDITED in het logvenster.
  - Bestanden en andere niet-tekst gaan ongewijzigd mee. Host en Content-Length bepaalt de browser zelf.
  - Cookies voegt de netwerklaag vaak pas later toe; die zie je dan niet in het venster.
  - Een aangepast verzoek kan niet onthouden worden.
- **De inhoud van verzoeken is nu zichtbaar.** In eerdere versies was die met de echte WebView2 nooit leesbaar.
- **Uiterlijk:** Windows 11-stijl die het lichte of donkere thema en de accentkleur van Windows volgt, met kleuren in het netwerkpaneel en een eigen pictogram.
- Overgestapt van .NET 8 (niet meer ondersteund) naar .NET 10.

## 0.4
- **Netwerkpaneel:** sleep de balk om het smaller of breder te maken. Met **Losmaken** wordt het een eigen venster, zodat browser en paneel elk op een eigen scherm gemaximaliseerd kunnen worden. De browser onthoudt de plaats.
- **Knoppen:** vorige, volgende, vernieuwen, startpagina (rechtsklik: deze pagina instellen), ☆ bewaren en Favorieten.
- **Privacy** is nu een echte privémodus en staat standaard aan: cookies, cache en geschiedenis verdwijnen bij het sluiten, dus ook aanmeldingen. Omschakelen herstart de pagina.
- **Netwerk:** IPv4-adres, DNS en MAC-adres van een Windows-adapter aanpassen. Dit geldt voor heel Windows en vraagt beheerdersrechten. IPv6 blijft ongewijzigd.
- **Willekeurig MAC-adres bij elke start van Windows:** een taak die als systeem draait, enkel na installatie met de MSI. Niet elke adapter ondersteunt dit. Bij verwijderen van de browser wordt het originele adres hersteld.
- `test/ui.ps1` en de workflow **UI test on real Windows** bedienen de browser op een echte Windows. Voer het script nooit op je eigen pc uit: het verandert netwerkinstellingen.

## Gewijzigd in 0.3.1
- Gewone modus vraagt niets meer: verzoeken gaan automatisch door en staan in het logvenster. Alleen met **Expert: AAN** wacht elk verzoek op toestemming.
- De browser start altijd in gewone modus. Reclame en onthouden blokkeringen worden in beide modi geblokkeerd.

## 0.3
**Adblock** (standaard aan). Eigen filtermotor voor de lijsten van Adblock Plus: EasyList, EasyPrivacy en EasyList Dutch. Ze worden opgehaald bij de eerste start en daarna ververst als ze ouder zijn dan vier dagen.
- Blokkeert reclame- en trackerverzoeken voordat ze vertrekken, verbergt reclameblokken en houdt ongevraagde popups tegen.
- Rechtsklik op de knop: toestaan op deze site, lijsten bijwerken of eigen filters bewerken.
- Niet ondersteund: scriptlets, `:has-text()` en andere uitgebreide regels. Reclame die van de site zelf komt, zoals in YouTube-video's, kan dus blijven.
- Verbergen werkt in de pagina en haar directe iframes, niet in iframes daarbinnen.

**VPN**, alleen voor deze browser. Kies bij VPN → VPN-instellingen een WireGuard-bestand (`.conf`) van je aanbieder, of een SOCKS5/HTTP-proxy zonder wachtwoord.
- WireGuard draait via het meegeleverde [wireproxy](https://github.com/windtf/wireproxy) (ISC-licentie): geen netwerkadapter en geen beheerdersrechten.
- Namen worden via de VPN opgezocht. Valt de VPN weg, dan laadt er niets meer.
- Zolang de tunnel loopt, kunnen andere programma's op dezelfde pc de lokale SOCKS5-poort ook gebruiken.
- Installers en updates van Windows en Edge zelf lopen niet door de VPN.
- Bij zelf bouwen zonder de workflow: zet `wireproxy.exe` naast `TransparentBrowser.exe`.

**Privacy** (sinds 0.10 standaard uit). Privémodus (sinds 0.4), strenge trackingpreventie van Edge en de vraag om niet te volgen (DNT en Sec-GPC). Rechtsklik: cookies, cache en geschiedenis wissen.

**Update** (tot 0.8: Motor). Vergelijkt eens per dag de WebView2 Runtime met de nieuwste Edge. Is hij ouder, dan start de browser Microsofts eigen installer, na controle van de handtekening. Een klik schakelt over op de nieuwe versie. Uitzetten kan met `AutoUpdateEngine` in `%LOCALAPPDATA%\TransparentBrowser\settings.json`.

## Gewijzigd in 0.2
- Compileert nu: `GetHeaderNames()` bestaat niet in WebView2.
- De MSI-definitie bouwt nu: `Files` mag in WiX 5 niet in een `Component` staan.
- WebView2-gegevens staan in `%LOCALAPPDATA%\TransparentBrowser`, want in Program Files mag de app niet schrijven.
- Het toestemmingsvenster opent pas nadat de WebView2-event is afgehandeld, en er is er maar één tegelijk open.
- Een onthouden blokkering geldt altijd, ook buiten de Expertmodus.
- Verzoeken van service workers en shared workers worden ook onderschept.
- Strenger maskeren: volledige JSON-waarden, multipart, URL-parameters en het logvenster.
- Enter keurt een verzoek niet meer goed.
- Een beschadigd regelbestand laat de app niet meer crashen; alle toestemmingen worden dan opnieuw gevraagd.
