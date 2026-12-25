<p align="center"><img src="docs/icon.png" width="160" alt="CineScout"></p>

# CineScout

**Ελληνικά** · [English](#english)

Βλέπεις τι είναι δημοφιλές ή φορτώνεις τη δική σου λίστα, και το CineScout ψάχνει κάθε ταινία και σειρά στον δικό σου διακομιστή [Prowlarr](https://prowlarr.com). Μετά τη βλέπεις αμέσως ή την κατεβάζεις. Υπάρχει για **Windows** και **Android**.

![Windows](docs/windows-el.png)

![Σειρές](docs/windows-series-el.png)

![Λήψεις](docs/windows-downloads-el.png)

![Player](docs/windows-player-el.png)

<p><img src="docs/android-discover.png" width="240" alt="Ανακάλυψη"> <img src="docs/android-list.png" width="240" alt="Λίστα"> <img src="docs/android-episodes-el.png" width="240" alt="Επεισόδια"> <img src="docs/android-results.png" width="240" alt="Αποτελέσματα"> <img src="docs/android-server.png" width="240" alt="Διακομιστής"></p>

## Τι κάνει

- **Ανακάλυψη:** δημοφιλή, νέα και κορυφαία, σε ταινίες και σειρές, ανά είδος και με αναζήτηση, στη σωστή σειρά. Αφίσα, βαθμολογία IMDb και περίληψη.
- **Σελίδα για κάθε τίτλο:** περιγραφή, ηθοποιοί, trailer, εικόνες και κριτικές. Για κριτικές, περισσότερες εικόνες και ελληνικές περιγραφές βάλε στις Ρυθμίσεις ένα δικό σου δωρεάν κλειδί από το [themoviedb.org](https://www.themoviedb.org/settings/api).
- **Προβολή** όσο κατεβαίνει το torrent, με δικό του player: αλλαγή ήχου, υπότιτλοι, συνέχεια από εκεί που έμεινες. Το βίντεο σβήνεται όταν κλείνεις τον player. Στα Windows γράφεται στον προσωρινό φάκελο ή σε όποιον διαλέξεις στις Ρυθμίσεις.
- **Σειρές** με σεζόν και επεισόδια στη σειρά, τίτλο, ημερομηνία, τι έχεις δει και πού σταμάτησες.
- **Συνέχισε να βλέπεις** από το ίδιο λεπτό, και μετά το επόμενο επεισόδιο.
- **Λήψη ολόκληρης σεζόν** με ένα πάτημα.
- **Στην τηλεόραση** με Chromecast, ή με το CineScout μέσα στην Android TV και το τηλεχειριστήριο.
- **Με το τηλεχειριστήριο:** μενού στα αριστερά, έντονο πλαίσιο, βέλη που πηδούν πιο μακριά όσο τα κρατάς, κάτω βέλος για υπότιτλους και ήχο, κουμπί για το επόμενο επεισόδιο και φωνητική αναζήτηση.
- **Ειδοποίηση για νέα επεισόδια** των σειρών σου.
- **Συγχρονισμός** υπολογιστή και κινητού στο Wi-Fi του σπιτιού, κρυπτογραφημένος.
- **Υπότιτλοι** μόνοι τους, πρώτα ελληνικοί και μετά αγγλικοί: από το ίδιο το torrent, το OpenSubtitles και, με δικό σου δωρεάν κλειδί, το SubDL. Ή από δικό σου αρχείο ή zip.
- **Λίστες:** εξαγωγές από IMDb, Letterboxd και Trakt, οποιοδήποτε CSV με στήλη τίτλου, ή κείμενο με έναν τίτλο ανά γραμμή (`Metropolis (1927)`, `The Lone Ranger S01E03`).
- **Αναζήτηση** στους indexers σου μόνη της, μόλις ανοίξεις έναν τίτλο. Φαίνεται μόνο ο σωστός τίτλος, με πρώτα την ποιότητα που θέλεις και τα περισσότερα seeds.
- **Λίγος χώρος;** Όταν μια ταινία δεν χωρά, όπως σε μια Android TV, κρατιέται μόνο το κομμάτι που βλέπεις. Για ταινία 4 GB φτάνουν 500 MB ελεύθερα.
- **Λήψη** που μένει, με ελληνικούς και αγγλικούς υπότιτλους δίπλα στο βίντεο. Συνεχίζει από εκεί που έμεινε. Στα «Άλλα…» υπάρχει και αποστολή στο πρόγραμμα λήψης του Prowlarr ή άνοιγμα στην εφαρμογή torrent της συσκευής.
- **Η IP σου φαίνεται** στις Λήψεις και στον player: η διεύθυνση που βλέπουν πραγματικά οι άλλοι στο torrent.
- **Δίκτυο:** όλα μόνο από μία διεπαφή δικτύου (Windows) ή μόνο μέσω WireGuard (Windows και Android).
- **Portable Prowlarr** για Windows με ένα κουμπί. Το κινητό το βρίσκει μόνο του στο σπίτι.
- **Μόνο διακομιστής**, χωρίς παράθυρο και με εκκίνηση μαζί με τα Windows, για έναν υπολογιστή που μένει ανοιχτός.
- **Χρήση εκτός σπιτιού**, με [αναλυτικό οδηγό](docs/remote-el.md).
- **Αυτόματες ενημερώσεις**, με έλεγχο SHA-256.

## Ξεκίνημα

1. Τρέξε το `CineScout-Setup-….exe` (χωρίς δικαιώματα διαχειριστή). Ή, για φορητή χρήση, αποσυμπίεσε το `CineScout-win-x64.zip` σε έναν φάκελο όπου μπορείς να γράψεις (όχι στο Program Files) και άνοιξε το `CineScout.exe`. Και τα δύο ενημερώνονται μόνα τους με τον ίδιο τρόπο.
2. Το Prowlarr κατεβαίνει, ξεκινά και συνδέεται **μόνο του** στο πρώτο άνοιγμα. Κατεβαίνει από την επίσημη σελίδα του, ελέγχεται το SHA-256 και μπαίνει στον φάκελο `tools`. Χωρίς υπηρεσία Windows, χωρίς δικαιώματα διαχειριστή. Το ενημερώνει το CineScout, χωρίς να πειράζει άλλο Prowlarr που τρέχει στον ίδιο υπολογιστή.
3. Πάτησε **Διακομιστής… → Άνοιγμα Prowlarr**: ανοίγει ήδη συνδεδεμένο. Πρόσθεσε τους indexers σου, με τον **[οδηγό βήμα βήμα](docs/indexers-el.md)**. Χρήστης, κωδικός, διεύθυνση και κλειδί API φαίνονται πάντα στο ίδιο παράθυρο, με κουμπί «Αντιγραφή». Το CineScout δεν περιέχει κανέναν.
   Έχεις ήδη Prowlarr; Σε εκείνο: *System → Backup → Backup Now* και κατέβασε το zip. Στο CineScout: **Διακομιστής… → Εισαγωγή ρυθμίσεων…**. Το αντίγραφο μένει ως `tools\prowlarr-defaults.zip` και χρησιμοποιείται μόνο του σε νέα εγκατάσταση. Με **Αποθήκευση αντιγράφου…** κρατάς τις ρυθμίσεις και το κλειδί API του portable Prowlarr σε ένα αρχείο, και στην εισαγωγή επιλέγεις αν θα επιστρέψει και το κλειδί. Περιέχει τα κλειδιά των indexers σου, οπότε μην το μοιράζεσαι. Μόνο τους indexers; **Αποθήκευση Indexers** και **Εισαγωγή Indexers**: οι άλλες ρυθμίσεις μένουν όπως είναι.
4. Προαιρετικά, για αποστολή σε δικό σου πρόγραμμα λήψης, πρόσθεσέ το στο Prowlarr: *Settings → Download Clients*.

**Κινητό:** άνοιξε το CineScout στο ίδιο Wi-Fi. Βρίσκει τον υπολογιστή μόνο του (ή με **Βρες τον υπολογιστή μου**). Αν οι δύο οθόνες δείχνουν τον ίδιο αριθμό, πάτησε **Επιτρέπεται** στον υπολογιστή. Αλλιώς πάτησε **Σύνδεση Android** στο μενού του υπολογιστή και σάρωσε το QR.

**Εγκατάσταση σε Android:** στον υπολογιστή πάτησε **Εγκατάσταση σε Android**. Δείχνει ένα QR για το κινητό και μια σύντομη διεύθυνση για την τηλεόραση.

**Android TV:** εγκατάστησε το ίδιο `CineScout.apk`, ή το μικρότερο `CineScout-armeabi-v7a.apk` αν έχει λίγο χώρο. Στον υπολογιστή πάτησε **Σύνδεση Android** και γράψε στην τηλεόραση τα 4 ψηφία που δείχνει: **Ρυθμίσεις → Γράψε τα 4 ψηφία**.

**Μόνιμος διακομιστής ή χρήση από έξω:** [οδηγός βήμα βήμα](docs/remote-el.md).

**Κάτι δεν δουλεύει;** Windows: **Ρυθμίσεις… → Αποθήκευση debug log…** Κινητό: **Ρυθμίσεις → Κοινοποίηση debug log**. Τα κλειδιά και οι κωδικοί σβήνονται, οι τίτλοι και οι αναζητήσεις όχι.

## Δίκτυο και VPN

![Δίκτυο](docs/windows-network-el.png)

- **Windows, «Δίκτυο…»:** κανονική σύνδεση, μόνο μία διεπαφή (π.χ. το VPN που ήδη έχεις), ή αρχείο `.conf` του WireGuard.
- **Μόνο το Prowlarr:** «Διακομιστής… → Δίκτυο του Prowlarr…», με δική του διεπαφή ή δικό του WireGuard.
- **Android, εικονίδιο με την κλειδαριά:** ρύθμιση WireGuard από αρχείο, QR ή επικόλληση.

Το WireGuard τρέχει μέσα στο CineScout, χωρίς δικαιώματα διαχειριστή, και αφορά μόνο αυτό. Από την επιλογή σου περνούν η προβολή, ο κατάλογος, οι αφίσες, οι υπότιτλοι, οι ενημερώσεις, τα ερωτήματα DNS και, στα Windows, οι αναζητήσεις του portable Prowlarr. Αν είναι εκτός, δεν στέλνεται τίποτα.

**Δεν** καλύπτονται: το πρόγραμμα λήψης σου (π.χ. qBittorrent), άλλη εφαρμογή torrent, ο browser, και Prowlarr σε άλλον υπολογιστή. Αυτά θέλουν δική τους ρύθμιση. Η συνομιλία του κινητού με το Prowlarr γίνεται απευθείας, όχι μέσα από το WireGuard του CineScout. Το ιδιωτικό κλειδί του WireGuard αποθηκεύεται στον φάκελο `data` (Windows) ή στον ιδιωτικό χώρο της εφαρμογής (Android).

## Φάκελοι στα Windows

| Φάκελος | Περιεχόμενο |
|---|---|
| `data` | λίστα, ρυθμίσεις, προσωρινά αρχεία προβολής, και στο `logs` το debug log |
| `tools\cinescout-net.exe` | η μηχανή δικτύου: torrent, διεπαφή, WireGuard |
| `tools\Prowlarr` | το πρόγραμμα Prowlarr |
| `tools\Prowlarr-data` | ρυθμίσεις, indexers και κλειδί του Prowlarr |
| `CineScout-Server.cmd` | ανοίγει το CineScout μόνο ως διακομιστή |
| `tools\Start-Prowlarr.cmd` | ξεκινά το Prowlarr χωρίς το CineScout |

Αντιγράφοντας όλο τον φάκελο, μεταφέρονται όλα μαζί.

## Ασφάλεια

Ο διακομιστής απαντά στο δίκτυο του σπιτιού και ζητά πάντα κωδικό ή κλειδί. Κλείνει για τις άλλες συσκευές αν ξετσεκάρεις το «Να συνδέονται κινητά…». Η σύνδεση εκεί είναι απλό HTTP, οπότε μην ανοίγεις τη θύρα του στο internet. Για χρήση από έξω ακολούθησε τον [οδηγό](docs/remote-el.md). Το QR περιέχει το κλειδί του διακομιστή.

Στην προβολή torrent η συσκευή συνδέεται απευθείας με άλλους: βλέπουν τη διεύθυνση IP σου και τους στέλνονται κομμάτια του βίντεο. Για να κρύβεται η διεύθυνσή σου, χρησιμοποίησε το «Δίκτυο».

Χρησιμοποίησέ το μόνο για περιεχόμενο που έχεις δικαίωμα να κατεβάσεις.

---

## English

See what is popular or load your own list, and CineScout looks up every movie and series on your own [Prowlarr](https://prowlarr.com) server. Then watch it right away or download it. For **Windows** and **Android**.

- **Discover:** popular, newest and best rated movies and series, by genre or by search and really in order, with posters and IMDb ratings.
- **A page for every title:** description, cast, trailers, images and reviews. For reviews, more images and Greek descriptions add your own free key from [themoviedb.org](https://www.themoviedb.org/settings/api) in Settings.
- **Watch** while the torrent downloads, in a built-in player with audio and subtitle choice that remembers where you stopped. The video is removed when the player closes. On Windows it is kept in the temp folder, or in one that you choose in Settings.
- **Series** as seasons and episodes in order, with titles, dates, what you watched and where you stopped.
- **Continue watching** from the same minute, and then the next episode.
- **Download a whole season** with one press.
- **On the TV** with Chromecast, or with CineScout on Android TV itself and its remote control.
- **Remote control:** menu at the left, a bright frame, arrows that jump further while you hold them, Down for subtitles and audio, a button for the next episode, and search by voice.
- **Notices of new episodes** of your series.
- **Sync** between computer and phone over the home Wi-Fi, encrypted.
- **Subtitles** load by themselves, Greek first and then English: from the torrent itself, OpenSubtitles and, with your own free key, SubDL. Or from your own file or zip.
- **Lists:** IMDb, Letterboxd and Trakt exports, any CSV with a title column, or text with one title per line.
- **Search** on your indexers starts by itself when you open a title. Only the right title is shown, your preferred quality and most seeders first.
- **Little space?** When a movie does not fit, as on an Android TV, only the part you are watching is kept. 500 MB free are enough for a 4 GB movie.
- **Download** to keep, with Greek and English subtitles next to the video. It goes on from where it stopped. Under More… you can also send it to Prowlarr's download client or open it in the torrent app of the device.
- **Your IP is visible** in Downloads and in the player: the address that the others in the torrent really see.
- **Network:** send everything through one network interface (Windows) or only through WireGuard running inside the app (Windows and Android), DNS and the portable Prowlarr's searches included. If it is down, nothing is sent. Your download client, the browser and a Prowlarr on another computer are not covered.
- **Automatic updates**, checked with SHA-256.
- **Portable Prowlarr** for Windows with one button: official download, SHA-256 check, no service, no administrator rights. CineScout keeps it up to date and never touches another Prowlarr on the same computer. It can have its own network interface or WireGuard configuration. The phone finds it at home by itself.
- **Only a server**, without a window and starting with Windows, for a computer that stays on.
- **Use from outside the home**, with a [step by step guide](docs/remote.md).

**Start:** run `CineScout-Setup-….exe` (no administrator rights). Or, as a portable program, unzip `CineScout-win-x64.zip` to a folder you can write to and open `CineScout.exe`. Both update themselves in the same way. Prowlarr is downloaded, started and connected **by itself** at the first start. Press **Server… → Open Prowlarr**, which signs you in without typing, and add your indexers with the **[step by step guide](docs/indexers.md)**. User name, password, address and API key are always visible in the same window, with Copy buttons. CineScout comes with none. To bring them from another Prowlarr, make a backup there (*System → Backup*) and use **Server… → Import settings…**; a copy stays as `tools\prowlarr-defaults.zip` and is used by a new installation. **Save backup…** keeps the settings and the API key of the portable Prowlarr in one file; when importing you choose whether the key comes back too. It contains your indexers' keys, so don't share it. For the indexers alone, use **Save Indexers** and **Import Indexers**: all other settings stay as they are. For the phone, open CineScout on the same Wi-Fi: it finds the computer by itself. If both screens show the same number, press **Allow** on the computer. Or press **Connect Android** and scan the code. Say Yes to the question about the Windows firewall.

**Android:** press **Install on Android** on the computer: it shows a QR code for a phone and a short address for a TV. Then open CineScout on the same Wi-Fi. It finds the computer by itself. Or press **Connect Android** in the side menu of the computer and scan the QR code. **Android TV:** install the same `CineScout.apk`, then **Settings → Type the 4 digits** that the computer shows there.

**Something does not work?** Windows: **Settings… → Save debug log…** Phone: **Settings → Share debug log**. Keys and passwords are blanked, titles and searches are not.

The server answers the home network and always asks for a sign-in or its key. Untick "Allow phones…" to close it to other devices. It uses plain HTTP there, so don't open its port to the internet; for use from outside follow the [guide](docs/remote.md). While watching a torrent, other people can see your IP address and receive parts of the video; use Network to hide your address. Use it only for content you have the right to download.

## Build

```
net/build.sh windows        # the network engine, first; also: linux (tests), android (needs ANDROID_NDK_HOME)
dotnet publish windows/CineScout -c Release -r win-x64 --self-contained true -o out
dotnet test windows/tests/CineScout.Tests      # PROWLARR_LIVE=1 also runs a real portable Prowlarr
cd android && ./gradlew testDebugUnitTest lintDebug assembleRelease
```

Needs .NET 10, Go, JDK 17, the Android SDK and NDK r27. Windows 10/11 x64, Android 8 or newer.

## Credits

Catalogue and posters: Stremio's Cinemeta add-on; missing posters: IMDb; images of series: TVmaze (CC BY-SA). This product uses the TMDB API but is not endorsed or certified by TMDB. Subtitles: OpenSubtitles through Stremio's add-on, and SubDL if you add a key. Both are outside services and may change or stop. Player: libVLC (LGPL). Torrents: anacrolix/torrent (MPL 2.0). Tunnel: wireguard-go (MIT). WireGuard is a registered trademark of Jason A. Donenfeld. CineScout is not connected to Prowlarr, Stremio or VideoLAN.
