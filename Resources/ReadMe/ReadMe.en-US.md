# GamePowerCenter (GPC) User Guide

## Introduction

GamePowerCenter (GPC) is a game collection and management platform inspired by QuickPlay. It helps organize Windows games and games for various emulators in one place, with text information and image collections for each title. GPC is designed to support most Windows and emulated games. It does not include copyrighted games, emulators, or other software; users must obtain those files themselves.

---

# 1. User Interface

The main window has three areas: the top command bar, the central content area, and the bottom status bar.

## 1.1 Top Command Bar

- **Run Game:** Select a game and click with the left mouse button to launch it with the default emulator. Right-click to choose from all available emulators.
- **Scan ROMs:** Scan game files after configuring the platform.
- **Keyword Search:** Enter a keyword. Five search-scope options are available beside the search field.
- **Edit Mode:** Enter edit mode before changing game text data. Click **Lock Data** to save, or **Discard** to cancel the edits and restore the previous data.
- **Clear:** Remove all data for the selected platform. This action cannot be undone after confirmation; back up your data first.
- **System Settings and Management:** Access GPC configuration and management functions.
- **Switch Mode:** GPC defaults to **Data Mode** and also offers **Card Mode**.
- **Help:** Access feature descriptions, settings information, and collection statistics.

## 1.2 Central Content Area

The left pane contains the platform tree, the middle pane displays game information, and the right pane displays game images in separate tabs. **Card Mode** presents games as cards with brief text and thumbnails, combining the middle and right areas. At Full HD (FHD), up to 18 cards can be displayed per page in a 6 × 3 layout.

### Default Platform Tree

- **Favorites:** Add frequently played or favorite games for quick access.
- **All Games:** Combines games from Arcade, Home Console, Handheld, and PC platforms for cross-platform browsing and search.
- **Arcade:** Primarily intended for MAME and MAME Softlist. Older arcade emulators such as Zinc, FinalBurn, and Raine are better placed under **Home Console**.
- **Home Console:** Organize games for systems such as the Nintendo Entertainment System and Super Nintendo.
- **Handheld:** Organize handheld games such as Game Boy titles.
- **PC:** Organize DOS emulator games and Windows games. GPC supports shortcuts, so games from Steam, Epic, and similar platforms can also be added.
- **Series:** Create your own series, such as Final Fantasy, Dragon Quest, or Castlevania. Each game can belong to only one series.

## 1.3 Bottom Status Bar

When a platform is selected, the status bar shows basic information such as its game count. It also displays status messages while operations are running.

---

# 2. Getting Started

## 2.1 Add a Platform

Right-click one of the **Arcade**, **Home Console**, **Handheld**, or **PC** categories and choose **Add Platform**. Enter the platform name, default game scan folder, and default file extension (for example, `.zip`).

Custom icons can be placed in the GPC folder at `icons\platforms`. Click **Update** to make them available in the icon list. **Online Image Search Platform Name** is used when searching for platform images through LaunchBox. Click **Save** when finished.

## 2.2 Add an Emulator

Right-click a platform and choose **Configure Emulators**. Click **Add Emulator**, then enter the emulator name, executable path, and default launch parameters. Save the settings. If a platform has multiple emulators, you can change their order.

## 2.3 Set Image and Manual Folders (Recommended, Optional)

Right-click a platform and choose **Configure Image and Manual Locations**. Set the source folder for each image type and the manuals folder. You can also specify a representative platform image (such as a console photo) and a platform description. When no game is selected, these items appear in the right image pane.

## 2.4 Scan ROMs

After configuring the platform and emulator, click **Scan ROMs** on the top bar and choose automatic or manual scanning. After scanning, games not already present in the list will be added.

## 2.5 Edit Game Data

Click **Edit Data** to enter edit mode and modify game text fields. It is recommended that you first add the required entries under **Game Type Management** and **Game Language Management** in **System Settings and Management**. Click **Lock Data** when finished.

## 2.6 Add Images

1. **Manually:** Rename the image to match the game filename and place it in the configured image folder.
2. **Drag and drop:** Drag an image into the right image pane.
3. **Online search:** Find and add images with GPC's online image search.

Only one image can be displayed for each game in each image category.

## 2.7 Add Manuals

For best results, drag the game's PDF manual directly into the right image pane. GPC automatically creates an image of the manual's cover page for easy browsing and identification.

---

# 3. Important Notes

- **MAME and Softlist differences:** Their setup procedures and default image types differ from those of other platforms. Follow the respective setup process.
- **Build the MAME database:** Before scanning ROMs, run **Analyze MAME.xml**. You can select an XML file generated by the MAME executable, or ask GPC to generate the database directly through the MAME executable. The other two data sources may be left blank if unavailable, but game type and language information will then be unavailable.
- **External MAME information:** You can configure `mameinfo.dat`, `history.xml`, and `command.dat`. Matching information for the selected game is displayed in the right image pane.
- **Softlist setup:** The first Softlist level creates only a game category. Open that category and create a platform before scanning. Before configuring the platform, place its XML file in the `hash` folder under the MAME directory.
- **Disc images and external tools:** Configure disc-image loading in the emulator settings. GPC also provides options to unload images when a game closes and to use software that maps a joystick to the keyboard.
- **Batch editing:** Select multiple games and right-click to batch-edit type, language, company, 18+, emulator, game media type, completed status, and classic series.
- **Import QuickPlay data:** Import INI files exported from QuickPlay to reuse existing text data without entering it again.
- **Rename a platform:** Export the platform to a ZIP file. On the default platform tree, right-click and select that ZIP, then enter the new platform name. This creates a new platform with the same contents. Verify it before deleting the original platform.
- **Game data field management:** Use **System Settings and Management → Data Mode Item Management** to show, hide, and reorder fields.
- **Backup and restore:** GPC provides backup and restore functions. Back up regularly to protect your collection from data errors or unexpected incidents.

---

# 4. Special Features

## 4.1 Multiple Languages

GPC supports Traditional Chinese, Simplified Chinese, English, Japanese, Korean, French, German, Spanish, Portuguese, and Italian. Change the language under **System Settings and Management → Interface Language**. Restart GPC for the change to take effect.

## 4.2 Groups

In Data Mode, select two or more games in the list to combine them into a group. This is useful when one game has multiple files or language versions. MAME and Softlist can also be configured to create groups automatically after scanning. By default, only the outer group container is shown; choose **Expand Group** to view its games.

## 4.3 Quick Copy Text

You do not need to enter edit mode. Hold `Alt` and right-click text in the Data Mode game list to copy it. If the selected item is a file path, GPC copies only the filename, not the full path.

## 4.4 Swap Game Title and Translation

English is generally recommended for game titles because online game information and images are often indexed by English names. Enter another language title in the **Translation** field. To prioritize translations in the list, choose either:

1. **Automatic swap by game language:** Automatically swaps the displayed title and translation when the game's language differs from the target language specified in **Game Name Management and AI Settings**.
2. **Force swap:** Swaps the title and translation regardless of the game's language.

## 4.5 AI Game Title Translation

GPC can translate game titles with AI. If the game's language differs from the target language in **Game Name Management and AI Settings**, right-click the game and choose **Search Translation**. Before using this feature, configure a model and API key for Gemini, Groq, or OpenRouter; at least one service is required. The target language is determined by the game's language in the list. API keys are encrypted with Windows DPAPI rather than stored as plain text.

## 4.6 Game Screenshots

While a game is running, press `Ctrl + Alt + C` to capture the current screen. GPC opens the image with the image viewer specified in **Image and Manual Application Settings**. You can also save screenshots directly to the game's Title or Screenshot image folder. Direct saving does not support ZIP image archives.

## 4.7 Screenshot Translation

Press `Ctrl + Alt + T` to capture the game screen and translate its text. The game's language must differ from the target language in **Game Name Management and AI Settings**, and a Gemini model and API key must be configured. The platform settings window provides an option to set the reference size for translated text.

## 4.8 Play Time

When a game is launched through GPC, its play time is automatically tracked and recorded. The time shown for a group container is the sum of the play times of all games in that group.

## 4.9 Tracking Games That Launch Through Multiple Processes

Some emulators and Windows games initially start a launcher rather than the process or window that actually runs the game. This can prevent GPC from tracking the game correctly and affect screenshots and play-time statistics. Open Windows Task Manager, identify the actual game window, and note a distinctive part of its name.

**Emulated games:** Open the emulator settings, enable **Emulator Executable Is a Launcher**, enter the name under **Actual Emulator Window Name**, and save.

**Windows games:** Add the following format to the game's notes: `WndName="{window name}"`. GPC will track and locate the game using that window name.

## 4.10 Force Show UI

If tracking settings are incorrect or a system issue occurs, GPC may not automatically restore its main window after a game closes. Right-click the GPC icon in the Windows notification area and choose **Force Show UI**. If used while the game is still running, GPC can no longer capture screenshots, translate screenshots, or track play time for that game.

## 4.11 Create Platform Basic Data

MAME and Softlist already provide basic game data, while other platforms do not. After editing game information, use **Create Platform Basic Data** to save the current platform data as basic data. If the platform is later cleared, rescanning can restore the original data, including group settings.

## 4.12 Game Data Integrity Diagnosis

Errors may accumulate while game data is added, edited, or deleted. This feature checks data integrity and attempts to repair some recognizable errors.

## 4.13 Find Similar Games Across Platforms

Right-click a game and choose **Find Similar Games Across Platforms**. GPC switches to **All Games** and searches using the original game's keywords, helping locate possible entries in the same series on other platforms.

## 4.14 Return to Original Platform

In **All Games**, right-click a game and choose **Return to XX Platform** to switch to the platform to which that game originally belongs.

## 4.15 Statistics

GPC provides collection statistics in three areas:

1. **Totals:** Overall game collection statistics.
2. **Image and Manual Statistics:** Collection status for each image type and manuals.
3. **Play Time Top 10:** The ten games with the longest recorded play time.

## 4.16 Image Completeness Indicator

When all required image types for a game have been collected, GPC can display a green circular indicator after the game filename. Enable this in **Image and Manual Application Settings**. Image types you do not plan to collect, such as 3D box art or promotional images, can be excluded from completeness calculations in the same settings.

## 4.17 Game Media Type

Game data includes a **Game Media Type** field with four additional choices besides the default option. Set it according to the media in your collection. This setting affects the image types displayed on the right in Data Mode, the image completeness indicator, and related statistics.

---

# 5. Feedback and Support

If you encounter a problem or have an idea for a feature or improvement, open **Help → Feedback and Support** and choose the appropriate item. GPC is currently maintained and developed primarily by an individual, so responses and feature work may not be immediate. Users with relevant experience are also welcome to join discussions and help answer questions so the GPC community can continue to grow.

Thank you to everyone for supporting and providing feedback on GamePowerCenter!
