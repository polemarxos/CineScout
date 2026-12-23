# How to add indexers

Indexers are the sites that CineScout searches. You choose them once, in Prowlarr, and it takes about two minutes. CineScout comes with none.

The same guide is in the app: **Server… → How to add indexers**.

### 1. Open Prowlarr

In CineScout for Windows press **Server…** and then **Open Prowlarr**. The page opens in your browser and signs you in by itself.

### 2. Press Add Indexer

It is at the top of the page, with a plus sign. A long list of sites opens.

![The Add Indexer button](indexers/add.png)

### 3. Make the list shorter with the filters

![The filters above the list](indexers/filters.png)

| Filter | Set it to |
|---|---|
| Protocol | **torrent** |
| Language | leave it empty |
| Privacy | **Public** (no account needed) |
| Categories | **Movies** and **TV** |

### 4. Click a site and press Test

A small window opens. Change nothing, and press **Test** at its bottom.

![The Test button](indexers/test.png)

### 5. Look at the answer

| | It means | What to do |
|---|---|---|
| ![Green tick](indexers/passed.png) | The site works | Press **Save** |
| ![Red exclamation mark](indexers/failed.png) | It does not answer now | Press **Cancel** and choose another one |

### 6. Add two or three more

Do steps 4 and 5 again. With more sites you find more, and it does not matter if one is down. Then go back to CineScout: it searches them all by itself, and so does your phone.

## If something goes wrong

- **Every site shows the red mark:** your provider may block these sites, or the network you chose for Prowlarr is not connected. See **Server… → Prowlarr's network…**.
- **The message mentions Cloudflare or FlareSolverr:** that site needs one more program. Choosing another site is easier.
- **A site stopped working:** click it in Prowlarr, press Test and, if it is red, **Delete**.
- **Another computer:** **Server… → Save Indexers** here and **Import Indexers** there. The file may hold keys, so don't share it.

Choose sites and videos that you have the right to use.
