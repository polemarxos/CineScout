<p align="center"><img src="docs/icon.png" width="160" alt="CineScout"></p>

# CineScout

**Ελληνικά** · [English](#english)

Βλέπεις τι είναι δημοφιλές ή φορτώνεις τη δική σου λίστα, και το CineScout ψάχνει κάθε ταινία και σειρά στον δικό σου διακομιστή [Prowlarr](https://prowlarr.com). Μετά τη βλέπεις αμέσως ή την κατεβάζεις. Υπάρχει για **Windows** και **Android**.

![Windows](docs/windows-el.png)

![Player](docs/windows-player-el.png)

<p><img src="docs/android-discover.png" width="240" alt="Ανακάλυψη"> <img src="docs/android-list.png" width="240" alt="Λίστα"> <img src="docs/android-results.png" width="240" alt="Αποτελέσματα"> <img src="docs/android-server.png" width="240" alt="Διακομιστής"></p>

## Τι κάνει

- **Ανακάλυψη:** δημοφιλή, νέα της χρονιάς και προτεινόμενα, σε ταινίες και σειρές, ανά είδος και με αναζήτηση. Αφίσα, βαθμολογία IMDb και περίληψη.
- **Προβολή** όσο κατεβαίνει το torrent, με δικό του player: αλλαγή ήχου, υπότιτλοι, συνέχεια από εκεί που έμεινες. Το βίντεο σβήνεται όταν κλείνεις τον player.
- **Υπότιτλοι** μόνοι τους, πρώτα ελληνικοί και μετά αγγλικοί, ή από δικό σου αρχείο.
- **Λίστες:** εξαγωγές από IMDb, Letterboxd και Trakt, οποιοδήποτε CSV με στήλη τίτλου, ή κείμενο με έναν τίτλο ανά γραμμή (`Metropolis (1927)`, `The Lone Ranger S01E03`).
- **Αναζήτηση** ενός τίτλου ή ολόκληρης της λίστας. Ο σωστός τίτλος μπαίνει πρώτος, μετά μετράνε η ποιότητα που θέλεις και τα seeds.
- **Λήψη** με το πρόγραμμα λήψης του Prowlarr, ή άνοιγμα με την εφαρμογή torrent της συσκευής.
- **Portable Prowlarr** για Windows με ένα κουμπί.

## Ξεκίνημα

1. Αποσυμπίεσε το `CineScout-win-x64.zip` σε έναν φάκελο όπου μπορείς να γράψεις (όχι στο Program Files) και άνοιξε το `CineScout.exe`.
2. **Διακομιστής… → Εγκατάσταση Prowlarr.** Κατεβαίνει από την επίσημη σελίδα του, ελέγχεται το SHA-256 και μπαίνει στον φάκελο `tools`. Χωρίς υπηρεσία Windows, χωρίς δικαιώματα διαχειριστή.
3. Σημείωσε τον κωδικό που εμφανίζεται, πάτησε **Άνοιγμα Prowlarr** και πρόσθεσε τους indexers σου. Το CineScout δεν περιέχει κανέναν.
4. Για την «Λήψη», πρόσθεσε το πρόγραμμά σου στο Prowlarr: *Settings → Download Clients*.

**Κινητό:** τσέκαρε «Να συνδέονται κινητά…», πάτησε **Σύνδεση κινητού…** και σάρωσε τον κωδικό από το CineScout του κινητού. Χρειάζεται το ίδιο Wi-Fi και ο υπολογιστής ανοιχτός.

## Φάκελοι στα Windows

| Φάκελος | Περιεχόμενο |
|---|---|
| `data` | λίστα, ρυθμίσεις και προσωρινά αρχεία προβολής |
| `tools\Prowlarr` | το πρόγραμμα Prowlarr |
| `tools\Prowlarr-data` | ρυθμίσεις, indexers και κλειδί του Prowlarr |
| `tools\Start-Prowlarr.cmd` | ξεκινά το Prowlarr χωρίς το CineScout |

Αντιγράφοντας όλο τον φάκελο, μεταφέρονται όλα μαζί.

## Ασφάλεια

Ο διακομιστής ξεκινά κλειστός: απαντά μόνο στον ίδιο υπολογιστή και ζητά κωδικό. Ανοίγει στο δίκτυο του σπιτιού μόνο αν το τσεκάρεις. Η σύνδεση εκεί είναι απλό HTTP, οπότε μην ανοίγεις τη θύρα στο internet. Το QR περιέχει το κλειδί του διακομιστή.

Στην προβολή torrent η συσκευή συνδέεται απευθείας με άλλους: βλέπουν τη διεύθυνση IP σου και τους στέλνονται κομμάτια του βίντεο. Το CineScout δεν έχει δικό του VPN.

Χρησιμοποίησέ το μόνο για περιεχόμενο που έχεις δικαίωμα να κατεβάσεις.

---

## English

See what is popular or load your own list, and CineScout looks up every movie and series on your own [Prowlarr](https://prowlarr.com) server. Then watch it right away or download it. For **Windows** and **Android**.

- **Discover:** popular, new and recommended movies and series, by genre or by search, with posters and IMDb ratings.
- **Watch** while the torrent downloads, in a built-in player with audio and subtitle choice that remembers where you stopped. The video is removed when the player closes.
- **Subtitles** load by themselves, Greek first and then English, or from your own file.
- **Lists:** IMDb, Letterboxd and Trakt exports, any CSV with a title column, or text with one title per line.
- **Search** one title or the whole list. The right title comes first, then your preferred quality and seeders.
- **Download** with Prowlarr's download client, or open it in the torrent app of the device.
- **Portable Prowlarr** for Windows with one button: official download, SHA-256 check, no service, no administrator rights.

**Start:** unzip `CineScout-win-x64.zip` to a folder you can write to, open `CineScout.exe`, press **Server… → Install Prowlarr**, write down the password, then add your indexers in Prowlarr. CineScout comes with none. For the phone, tick "Allow phones…", press **Connect phone…** and scan the code (same Wi-Fi).

The server starts closed: this computer only, sign-in required. On the home network it uses plain HTTP, so don't open its port to the internet. While watching a torrent, other people can see your IP address and receive parts of the video; CineScout has no VPN of its own. Use it only for content you have the right to download.

## Build

```
dotnet publish windows/CineScout -c Release -r win-x64 --self-contained true -o out
dotnet test windows/tests/CineScout.Tests      # PROWLARR_LIVE=1 also runs a real portable Prowlarr
cd android && ./gradlew testDebugUnitTest lintDebug assembleRelease
```

Needs .NET 10, JDK 17 and the Android SDK. Windows 10/11 x64, Android 10 or newer.

## Credits

Catalogue and posters: Stremio's Cinemeta add-on. Subtitles: OpenSubtitles through Stremio's add-on. Both are outside services and may change or stop. Player: libVLC (LGPL). Torrents: MonoTorrent (MIT) and libtorrent4j (MIT). CineScout is not connected to Prowlarr, Stremio or VideoLAN.
