# FreeW3 Chat: ontwerp

Nog niet gebouwd. Dit legt vast wat er afgesproken is.

## Uitgangspunten
- Rechtstreeks van toestel naar toestel, zonder centrale server. Wie elkaars code niet vooraf heeft, bestaat niet voor elkaar: geen zoekfunctie, geen verzoeken, en geen antwoord op een onbekende.
- Alles is end-to-end versleuteld: tekst, bestanden, geluid, beeld, voicemail en videomail.
- Er is geen hoofdsleutel en geen systeemsleutel. Een sleutel die in elk programma zit, is een achterdeur.
- Bewezen bouwstenen, geen eigen cryptografie. De code is niet onafhankelijk nagekeken; dat staat duidelijk op het scherm.

## Verbinden
- Code (ook als QR): publieke sleutel van de persoon, adres en poort. Beide kanten voeren elkaars code in.
- Eén van de twee moet bereikbaar zijn: een open poort met een vast IP, of een naam die een wisselend IP volgt.
- Noise met wederzijds bekende sleutels, X25519 samen met ML-KEM-768, AES-256-GCM, en doorlopend nieuwe sleutels. Het eerste pakket bewijst dat je de code kent; anders sluit de poort zwijgend.
- Keuze "Alleen via de VPN": valt de VPN weg, dan stopt het gesprek. Nooit stil terug naar de gewone verbinding. Bereikbaar zijn achter een VPN vraagt een aanbieder die een poort doorstuurt.
- Geluid en beeld gaan door dezelfde verbinding, niet via WebRTC: geen hulpservers, geen lek van het IP-adres. Bij weinig bandbreedte zakt eerst de beeldkwaliteit.

## Gebruik
- Contactenlijst zoals vroeger bij MSN: groen online, oranje weg, rood niet storen, grijs offline. Naam met statuszin, buzz (uit te zetten).
- Emoji, antwoorden, gelezen, aan het typen, foto's en bestanden, berichten die verdwijnen, bellen, videobellen, scherm delen.
- Standaard wordt een gesprek niet bewaard.

## Meer toestellen
- Eén hoofd-FreeW3 beheert de contacten. Andere pc's en gsm's koppel je met een QR-code die kort en één keer geldig is.
- Elk toestel heeft een eigen sleutel, ondertekend door de hoofd-FreeW3. Contacten krijgen een melding als er een toestel bijkomt. Ontkoppelen werkt meteen.
- Een gsm is op mobiel internet niet bereikbaar. Hij houdt contact met de hoofd-FreeW3, die de versleutelde pakketjes doorgeeft zonder ze te kunnen lezen. Staat die uit, dan probeert de gsm contacten met een open poort rechtstreeks.
- Android-app: volledige chat, geluid en beeld. Enige instelling: de QR-code scannen. Daarnaast vraagt Android zelf toestemming voor camera, microfoon, meldingen en werken op de achtergrond. Meldingen zonder Google. Installeren met een APK.

## Community-opslag (voor wie offline is)
- Elke pc reserveert ruimte (begin: 1 GB, 14 dagen) voor versleutelde stukjes van leden van dezelfde community. Een gsm bewaart niets voor anderen.
- Bericht versleutelen voor de ontvanger, dan verdelen met foutcorrectie (Reed-Solomon, bijvoorbeeld 10 van 20 volstaan). Elk stukje heeft een eigen controlegetal; beschadigde stukjes worden hersteld uit de rest.
- Op een stukje staat alleen een wisselend nummer dat enkel zender en ontvanger kunnen berekenen. Bewaarders zien niet van wie, voor wie of wat.
- Weinig leden: volledige versleutelde kopieën in plaats van stukjes.
- Na ophalen stuurt de ontvanger een wisopdracht. Verlopen stukjes verdwijnen vanzelf.
- Alleen leden met de communitycode krijgen ruimte, met een maximum per lid.

## Volgorde
1. Codes, verbinding en tekst tussen twee pc's
2. Bestanden, geluid, beeld
3. Meer pc's
4. Community-opslag, voicemail en videomail
5. Android-app
