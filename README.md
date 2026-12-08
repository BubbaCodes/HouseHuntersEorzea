<p align="center"><img src="icon.png" width="128" alt="House Hunters - Eorzea icon"></p>

# House Hunters - Eorzea

House Hunters - Eorzea is a Dalamud plugin that lists the houses for sale on your world, lets you filter and track plots, and tells you in chat when you log in if a plot matches what you are looking for.

> **Early release:** it has not been validated in a live game client yet, and the listings are community data that can be out of date.

## Install in-game

1. In-game, enter `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row:
   `https://raw.githubusercontent.com/BubbaCodes/HouseHuntersEorzea/main/repo.json`
3. Click **+**, enable the repository, then click **Save and Close**.
4. Enter `/xlplugins`, search for **House Hunters - Eorzea**, and click **Install**.
5. Enter `/househunters` to open or close the window.

## Using the window

- **World** shows your character's home world by default. Use the dropdown to look at any other world, grouped by data center.
- **Houses for sale** lists open plots with district, ward, plot number, size, price, who can buy it, status, bids, and time left. Filter by size, district, ward, and buyer type, and sort by location, price, size, bids, or time left. Click a row to open its plot details.
- **Looking for** is where you set what you want: preferred sizes and districts, and who can buy it (private, Free Company, or anyone). Turn on **Also show non-preferred districts** to be told about matching plots in other districts too; they are marked `~` so you can decide whether to bid.
- **Tracked plots** lets you track a specific plot, or a combination of district, ward, plot, and size. Use `0` for any ward or plot.
- **Help and settings** turns the login messages on or off.

## Chat message at login

When you log in, House Hunters checks your home world, the world you selected, and any worlds you track, then prints to the chat log:

- **Bidding status:** whether bidding is open or closed, when it started or when the next round begins, when it ends, and how long is left.
- **Matches:** how many plots match what you are looking for. Click a plot name in the message to open its details.

## Plot details

Click a plot in the list or in the chat message to see:

- location (district, ward, plot) and size
- cost
- whether it is for **private** buyers, **Free Company** buyers, or **both**
- current availability, such as accepting entries, results period, or not accepting entries
- how many bids (entries) it has
- time left before bidding ends
- when the data was last updated

Placing a bid still happens at the plot's in-game placard.

## Where the data comes from

Listings come from [PaissaDB](https://paissadb.zhu.codes/), a community database filled in by players' game clients. House Hunters only reads it. It sends no character names, no account information, and no other personal data; the service can see your IP address and the plugin's name and version, as any website does. Refreshes are limited to a few per minute.

PaissaDB numbers wards and plots from zero; House Hunters converts them to the in-game numbering, which starts at one.

Because the data is crowd-sourced, some plots may be missing or old. When the end time of a plot's bidding round has already passed, its status is shown as unknown instead of guessed. Bidding start times are estimated from the end of the round and the usual round length, and are labelled as estimates.

## Known limitations

- It has not been tested in a live game client yet.
- It does not teleport you to a plot, and it does not place bids.
- Bidding start times are estimates.

## Developing

Build with the Dalamud development assemblies installed. In `/xlsettings` > **Experimental** > **Dev Plugin Locations**, add the full path to `bin\Release\HouseHuntersEorzea.dll`, then enable it in `/xlplugins`.
