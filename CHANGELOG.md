## 1.14.8

- CineScout warns about torrents that may not be the movie. It is a hint and not proof, so nothing is blocked.
- In the list, ⚠ marks a copy of a film that is not out for home viewing yet (this needs your free TMDB key), and a file that is far too small for the quality in its name.
- As soon as the file list of the torrent is here: a video whose name has nothing to do with the title, or a program among the files. When the video opens: a length far below the movie's. CineScout then asks: Choose another, or Play anyway.
- Downloads show the same hint about the name and programs.

## 1.14.7

- When CineScout opens for the first time after this update, it says once, on Windows and Android, that it is for lawful use only and that the user is responsible for what is searched for, watched or downloaded. The same text is in the README.

## 1.14.6

- Windows: after changing the network, posters and the catalogue go on loading. Before, they stopped until CineScout was started again.

## 1.14.5

- Indexers that don't work are named in the search, on Windows and Android. Before, they counted as answered.
- A slow indexer no longer delays the further tries when nothing was found: each indexer goes on at its own speed.

## 1.14.4

- Torrents appear as soon as the first indexer answers, on Windows and Android. Before, the list stayed empty until the slowest one had answered. A line says which indexers are still being waited for.
- An indexer that fails no longer matters while others answer.
- The debug log says how long each indexer took and how many results it had.

## 1.14.3

- Windows: Settings → Folder for streaming. The video that you watch is now written in the temp folder of Windows, or in any folder that you choose, for example on another drive. Before, it was always next to the program. If the chosen drive is missing, the temp folder is used and the player says so.
- While watching, the button for the audio lists only the audio tracks of the video. On a TV it opened the list of the subtitles, with the audio far below. Down still opens both together.
- The line that turned the sound off is gone from that list, on Windows and Android.

## 1.14.2

- Windows: CineScout now updates its portable Prowlarr. Prowlarr used to update itself, and its updater ends every Prowlarr of the computer, also one that belongs to another program. Now only CineScout's own is stopped, for a few seconds, once a new version is downloaded and checked and nothing is going on.
- Windows: if a new Prowlarr does not start, the old one comes back with its settings.
- The first start after this update restarts Prowlarr once. With "Install new versions by themselves" switched off, Prowlarr is updated only with the button in the Server window.

## 1.14.1

- Windows: a new version is noticed within half an hour while CineScout stays open. It looked only every six hours, and a try that failed was not repeated earlier.
- Windows: updates are also found behind a VPN whose address asked GitHub too often.
- Android: looks for a new version when you come back to the app, not only when it starts.

## 1.14.0

Android TV, for the remote control:

- A bright frame shows where you are, and the pictures no longer disappear behind a grey veil.
- The app starts on Continue watching, and Back returns to the same poster.
- The menu is at the left side, so it is always one step away.
- In a video the arrows move 10 seconds for each press. Held down, the steps grow to 30 seconds and one minute, and the video jumps once, when you let go.
- Down opens a large list of subtitles and audio beside the picture. Back closes what lies over the picture first.
- The keyboard only opens when you press OK on the search.

For phones too:

- At the end of an episode there is a button for the next one. It comes from the same torrent when that is a whole season, otherwise the best release is looked for.
- Search by voice, where the device can listen.
- Back from a title, the wall of posters stands where it was. Back also clears a search.

## 1.13.2

- Watching freezes less. The video used to start with the first few seconds it got, while people were still connecting, and then it stood still. Now some seconds of video are collected first: about 6 with a quick torrent, up to 25 with a slow one. A slow torrent therefore starts a little later. The same happens after a jump.
- When the picture stands still all the same, enough is collected before it goes on, instead of stopping again a moment later.
- Android TV: a title can be taken out of Continue watching with the remote control. The question that a long press on OK opens went away as soon as OK was let go.
- Android TV: updates need much less room. The new version was kept up to three times while it was installed, about 250 MB in all, and with little storage Android refused it. Now it goes straight to Android's installer, and TVs get a file of half the size (`CineScout-armeabi-v7a.apk`). CineScout also clears its own temporary files first, and what a video left behind when the TV ended the app. If there is still too little room, the app says so.
- The debug log notes jumps and, on Windows, pictures that the computer was too slow to show.

## 1.13.1

- Android TV: watching no longer fills the storage. The first movie after installing could be loaded whole, although it did not fit, because the free space was not known yet; then the TV warned about its storage and the movie stopped. The space is now measured again right before the movie starts, taken at once, and with little space only about 160 MB are used.
- If something else fills the storage, the movie waits and goes on by itself when there is room again. Before, it ended.
- Android: the question "Is this your computer?" comes reliably. The app looked for the computer only once, when it opened. Now it goes on looking until it finds it, also when the Wi-Fi connects late or CineScout is opened on the computer afterwards.
- When Prowlarr answers on the computer but CineScout does not, the app says what to do: open CineScout there, or let this device through the firewall.
- Windows: CineScout notices when a firewall rule keeps your phone and TV out, and names the rule. Such a rule can appear after an update, because some firewall programs block a program whose file changed. **Connect Android → It doesn't connect** removes it, and says so if another program puts it back.

## 1.13.0

- Movies that are bigger than the free space can be watched, for example 4 GB on an Android TV with 500 MB free. CineScout sees by itself that the movie does not fit and keeps only a part of it around the place you are watching: at most half of the free space, never more than 1 GB. The rest is loaded again if you jump back. It needs about 160 MB free. Works on Windows too.
- Android 11: downloads get their subtitles. This version of Android refused the files in the Download folder; they are kept inside the app now.
- A download whose subtitles could not be fetched at that moment asks for them again.
- Android 8 and 9, for older TVs; there, downloads are kept inside the app. The same CineScout.apk is for phones, tablets and Android TV.

## 1.12.0

- Subtitles from more places. Files that come inside the torrent are used first, because their timing fits. OpenSubtitles is searched as before, and SubDL too if you put your own free key in Settings. The best match of all is shown by itself, and the Subtitles menu says where each one comes from.
- If one site is down or gives a broken file, the next one is used.
- Downloads keep the subtitles of the torrent next to the video, in your two languages.
- Subtitles from a file: a zip can be opened directly. For Greek there is also a shortcut to subs4free, which opens in the browser with the title copied.
- New guide, How to add indexers: in Server… on Windows, on the Prowlarr page on Android, and in docs/indexers.md.

## 1.11.0

- A video starts sooner. Most addresses in a torrent are switched off, and each of them used to block a place for seconds. Now about 30 are tried a second, as other torrent programs do. In a test with mostly dead addresses the first 6 MB came in half the time.
- After a jump the picture comes back sooner. At the beginning and after every jump the next parts are loaded in order, instead of parts from all over the next 48 MB. While it runs, more and more is kept in store, as before. In a test with a slow torrent the picture stood still for 3 to 10 s after a jump; before, up to 33 s.
- When the picture has to wait for its data, the bar comes up and says Loading, with the speed.
- When the table of contents of a video stands at its end, it is asked for at once and not only after the beginning.
- With a chosen network interface or WireGuard, people are now also reached over uTP. It uses only the chosen network, like everything else.
- Prowlarr server: **Save Indexers** and **Import Indexers**, for only the indexers, with their keys, tags and FlareSolverr. Import takes that file, or only the indexers out of a whole Prowlarr backup. One with the same name is replaced, the others stay, and no other setting changes.
- Prowlarr server: **Start Prowlarr with Windows**. From the next sign-in Prowlarr starts by itself, with its own network if one was chosen, and goes on without CineScout. The same button stops it again. "Server for another PC…" is gone; the indexers move with Save Indexers and Import Indexers.
- Windows: there is now also a Setup (`CineScout-Setup-1.11.0.exe`), without administrator rights. The zip stays, and the updates by themselves go on exactly as before, with the zip. Choosing the folder of a portable copy in the Setup keeps its list, settings and Prowlarr.
- While a video opens, the player says how many people it is connected to and how much has come.

## 1.10.0

- New setting "Remove blank movies", on from the start: movies and series that nobody has a poster for are not shown in Discover. My list always shows everything.
- Windows: Install on Android, in the side menu above Connect Android. A QR code downloads the newest APK on a phone. For a TV there is a short address to type, which is this computer's own and leads to the APK on GitHub.

## 1.9.0

- The lists are really in order now. Popular: the most watched first. Newest first: by day, this year and then the years before it, also inside a genre. Best rated: among the 500 most watched titles. A search can be ordered by best match, newest or oldest. Before, they came in the mixed order of the source.
- Searching starts by itself when you open a title or an episode, and while you type in Discover. The Search and Search all buttons are gone. Only releases of the right title are shown.
- Windows: a loading screen at the start. CineScout waits until its Prowlarr has started, connects, and then loads the titles. If something does not work, or if you press "Open without waiting", the app opens anyway and goes on trying by itself.
- My list is a wall of posters with the state of every title, filters for movies and series, and an order.
- Windows: Downloads is a page of the main window, with posters and progress.
- Downloads show under which IP address and country your torrents are seen, and for every torrent the address that the other people in it really see, as they report it themselves.
- Connect Android, in the side menu of Windows: besides the QR code, four digits that work for five minutes and for one device. For a TV, which has no camera.
- Android TV: CineScout appears among the TV's apps and works with the remote control, also in the player.
- New versions install themselves. Windows: when CineScout closes, or when nothing goes on while it runs without a window. Android 12 and later: over Wi-Fi while you don't use the app, after you allow it once. It can be turned off in Settings.
- The TMDB key is hidden until its box is used.
- Removing a finished download no longer writes a harmless error to the log.

## 1.8.0

- New design. Windows: a side menu, the posters over the whole window, and one page per title that opens next to them. Round corners, dark drop-downs and a header that shrinks in small windows. Android: the same page for a title, and posters in My list.
- Every title has details, trailers, images and reviews: description, cast, director, writer, awards and country. Trailers and links open in the browser or in YouTube.
- The player shows the IP address and country that the other side sees, asked through the same way as the video, and which network it uses. Green = only the chosen network, orange = normal connection.
- With a free key of your own from themoviedb.org (Settings): reviews, many more images and Greek descriptions. The phone gets the key when it connects to the computer.
- Posters that the first source does not have now come from IMDb. When nobody has one, the card says so.
- Windows: a poster that did not load because of the connection is tried once more.
- Use from outside: a clear message when the address is a plain IP, or that of the VPN and not of the home.

## 1.7.0

- Windows: at its first start CineScout downloads Prowlarr, starts it and connects to it by itself. Nothing to press and nothing to type. If the download breaks off, it tries again.
- Server window: user name, password, address and API key of Prowlarr are filled in by themselves and always visible, each with a Copy button.
- Open Prowlarr signs you in without typing.
- A portable Prowlarr from an older version gets a new password once, because CineScout did not know the old one.
- Fixed: when an import of settings failed and the old ones came back, a leftover of an earlier import could bring back an older state, without the newest indexers.

## 1.6.0

- The portable Prowlarr answers the home network at the computer's own address by itself, also after the router gives another one. Sign-in and API key are always required.
- The phone finds the computer by itself. Without a QR code: compare six digits and press Allow on the computer. When the address changes, the phone follows only a computer that proves it has the right key.
- Prowlarr can have its own network: one network interface or its own WireGuard configuration. If that is down, nothing goes out, from its very first request.
- Only a server: CineScout can run without its main window, next to the clock. "Server for another PC…" makes one zip with Prowlarr, its settings and indexers.
- Start with Windows: after signing in, or as soon as the computer turns on, also when nobody signs in.
- Use from outside the home: Tailscale is recognised by itself, or an own https address. The phone changes between home and outside by itself. Step by step guide in docs/remote.md.
- Debug logs in Windows, Android, the network engine and Prowlarr, with a button that puts them in one zip. Keys and passwords are blanked.
- Windows: one question about the firewall instead of a phone that does not connect. The rule lets in only private addresses.
- Fixed: a busy Prowlarr could be taken for a stopped one while its settings were imported; after a failed change of network, Prowlarr could stay on the old one for a while; opening an episode from Continue watching could jump back to the list of episodes; with a VPN on the phone the home address was not always reached.

## 1.5.0

- Continue watching: a row on the first page. One press goes on from the same minute with the same release. After the end of an episode, the next one appears there.
- Download a whole season, with subtitles. It prefers one release with the whole season, and shows the size before it starts.
- Play on a TV with Chromecast, from the player. No Google account or Google service is needed.
- New Settings page: two subtitle languages out of 32, size, colour and dark box. The look can also be changed in the player.
- New episodes: a notice for the series of your list. On the phone twice a day, also when the app is closed; on Windows while the app is open.
- Sync between computer and phone: the list, what was watched and the minutes. Straight over the home Wi-Fi, encrypted with a key that travels only in the QR code.
- One QR code connects the phone to the searches and to the sync.

## 1.4.1

- Windows: the Server window fits small and enlarged screens; it scrolls when there is not enough room.

## 1.4.0

- Download keeps the video, with Greek and English subtitles next to it under the same name. Downloads page with progress, pause, continue and play, in both apps. After a crash, a restart or a change of network it goes on from where it was.
- Android: downloads go on in the background with a notice. Files are in Download/CineScout. The app asks before using mobile data.
- Windows: fewer buttons. Watch and Download stay in view, the rest is under More….
- Windows: Save backup… keeps the Prowlarr settings and its API key in one file, and Import settings… can bring the API key back too.
- Windows: a lost Prowlarr, a catalogue that did not load and a network engine that ended are tried again by themselves. The computer does not go to sleep during a video or a download. Opening the app twice shows the open window.
- A connection that breaks is no longer taken for the end of the video.
- Fixed: big videos on 32-bit phones and a full disk could end the network engine; giving up on a video could stop the one opened after it; an error page from the catalogue could close the Android app; a video watched to its end was not always marked as watched; a backup made with a chosen network could bring back a proxy that does not exist.

## 1.3.0

- Series are shown as seasons and episodes in order, with title, date, what was watched and where you stopped. Choosing an episode searches for it.
- Windows player: the bottom bar and the mouse pointer hide while the video plays, in a window too, and come back when the mouse moves. The bar no longer changes the size of the picture.
- Windows: import the settings of another Prowlarr (indexers, download clients) from its backup file.

## 1.2.1

- Windows: Copy buttons next to the Prowlarr user name and password.

## 1.2.0

- Network: choose one network interface on Windows, and everything goes only through it.
- WireGuard inside the app for Windows and Android: load a .conf file (or scan its QR code on the phone). No administrator rights, and the rest of the computer or phone is not affected.
- If the chosen way is down, nothing is sent: watching, catalogue, subtitles, name lookups and the searches of the portable Prowlarr.
- The apps look for new versions and install them.

## 1.1.0

- Discover: popular, new and recommended movies and series with posters, ratings and descriptions, by genre or by search.
- Watch a result while it downloads, in a built-in player for Windows and Android.
- Greek and English subtitles load by themselves; subtitles from a file, delay, audio choice.
- Continues from where you stopped.

## 1.0.0

- First version for Windows and Android.
- Lists from IMDb, Letterboxd, Trakt, CSV and plain text.
- Search one title or the whole list through Prowlarr.
- Send to Prowlarr's download client, or open in the torrent app of the device.
- Portable Prowlarr for Windows with one button, and phone pairing with a QR code.
