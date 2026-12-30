# 모든 플레이어 (EveryPlayer)

**한국어** · [English](#english)

음악, 영상, 인터넷 라디오, 유튜브를 작업표시줄에서 바로 조작하는 플레이어입니다. 1.1.1까지의 이름은 TaskPlayer입니다. Windows 10(2004 이상)/11 64비트용입니다.

![작업표시줄 위에 재생목록이 열린 모든 플레이어](docs/ko-1-playlist-dark.jpg)

## 다운로드와 설치

- **[Microsoft Store](https://apps.microsoft.com/detail/9N933W2KGWZT)**: 가장 간단한 방법입니다. Windows 경고가 없고 업데이트가 자동으로 설치됩니다.
- **[GitHub Releases](https://github.com/blueriderx/EveryPlayer/releases/latest)**: 아래 파일을 직접 받습니다.

| 파일 | 용도 |
| --- | --- |
| `EveryPlayer-Setup-<버전>.msi` | 설치본. 관리자 권한과 .NET이 필요 없습니다. 둘 중 고민되면 이 파일을 받으세요. |
| `EveryPlayer-<버전>-portable.exe` | 설치 없이 실행하는 휴대용. [.NET 10 데스크톱 런타임](https://dotnet.microsoft.com/download/dotnet/10.0)(x64)이 필요합니다. |

- **첫 실행:** GitHub에서 받은 파일은 코드 서명이 없어 Windows SmartScreen 경고가 나올 수 있습니다. **추가 정보 → 실행**을 누르면 됩니다.
- 기본 설치 위치는 `%LOCALAPPDATA%\Programs\EveryPlayer`이며 시작 메뉴에 등록됩니다.
- 새 버전 MSI를 실행하면 실행 중인 플레이어를 닫고 업그레이드합니다. 재생목록과 설정은 유지됩니다. TaskPlayer가 설치돼 있으면 재생목록과 설정을 이어받고 대체합니다.
- 제거: Windows 설정 → 앱 → 설치된 앱 → 모든 플레이어. 재생목록과 설정은 `%APPDATA%\EveryPlayer`에 남습니다.
- 앱과 설치 마법사는 한글 Windows에서는 한국어, 그 외에는 영어로 나옵니다. 앱의 언어는 설정에서 바꿀 수 있고 바로 적용됩니다.

## 사용법

| 동작 | 결과 |
| --- | --- |
| 바의 ⏮ ▶ ⏭ | 이전 곡 / 재생·일시정지 / 다음 곡 |
| 작은 바의 오른쪽 끝 버튼 | 파일 열기 (고른 파일을 바로 재생) |
| 바의 제목·앨범아트 클릭 | 플레이어 열기·닫기 |
| 바 위에서 휠 | 음량 조절 |
| 바의 제목 부분을 좌우로 끌기 | 바 위치 이동 |
| 바 또는 트레이 아이콘 우클릭 | 메뉴 (재생, 파일·폴더 추가, 설정, 종료) |
| 바 또는 플레이어에 파일·폴더·링크 끌어다 놓기 | 재생목록에 추가 |
| 바 우클릭 → 작업표시줄 플레이어 작게 | 절반 너비로 바꾸기 (커버, 제목과 진행 막대, 버튼) |
| 커버 누르기 | 커버 → 막대 → LED → 물결 → 원 효과로 바꾸기 (재생 중인 소리에 맞춰 움직이고, 커버는 뒤 배경으로 보임). 커버만 볼 때는 제목 뒤에 막대가 은은하게 나옴. 작업표시줄 플레이어의 커버에도 같은 효과가 나옴 |
| 제목 오른쪽 위 버튼 (커버만 볼 때) | 제목 뒤 효과를 막대 → LED → 물결 → 끔으로 바꾸기 |
| 제목 줄의 이퀄라이저 버튼 | 10개 대역 조절과 기본 제공 곡선 10가지. 유튜브에는 적용되지 않음 |
| 설정 → 곡 사이 무음 건너뛰기 | 음악 파일 앞뒤의 무음을 빼고 재생 (영상과 인터넷 제외) |
| 진행 막대 아래 `1×` | 재생 속도 0.5~2배 (음높이는 그대로). 휠로도 바뀌고, 다시 켜면 1배로 돌아옵니다 |
| 진행 막대 아래 `A-B` | 구간 반복. 시작에서 한 번, 끝에서 한 번, 해제할 때 한 번 누릅니다 |
| 설정 → 곡 간 음량 맞추기 | 곡마다 다른 크기를 재생할 때 맞춤 (파일은 바꾸지 않음) |
| 설정 → 곡 이어 섞기 | 음악 파일의 끝과 다음 곡의 시작을 1~12초 겹침 |
| 설정 → 긴 제목 흐르게 하기 | 작업표시줄 플레이어에 다 들어가지 않는 제목이 재생 중에 옆으로 흐름 (마우스를 올리면 전체 제목 표시) |
| 설정 → 제목 대신 파일명 표시 | 확장자를 뺀 파일명으로 보여 줌 (인터넷과 cue 곡은 제목) |
| 곡 옆 하트 | 즐겨찾기에 넣고 빼기 |
| 재생목록 옆 `+` | 새 재생목록. 이름 바꾸기 `F2`, 삭제 `Delete` |
| 곡 우클릭 → 다른 재생목록에 넣기 | 고른 곡을 다른 목록에 추가 |
| 곡 우클릭 → 태그 편집 | 제목, 아티스트, 앨범, 장르, 연도, 번호, 커버를 파일에 저장 (여러 곡도 한 번에) |
| 메뉴 → 파일 열기 | 고른 파일을 바로 재생 (`파일 추가`는 목록에 더하기만 함) |
| 폴더 탭 | 재생목록과 상관없이 PC의 폴더를 탐색기처럼 골라 듣기. 왼쪽은 폴더 트리, 오른쪽은 고른 폴더의 하위 폴더와 곡이며, 창이 좁으면 오른쪽만 나옵니다. 마지막에 고른 폴더는 다시 켜도 그대로 나옵니다 |
| 폴더 탭에서 두 번 누르기 또는 Enter | 폴더는 열고, 곡은 재생 |
| 폴더 탭에서 Backspace 또는 Alt+↑ | 상위 폴더로 |
| 재생목록의 곡을 끌기 | 순서 바꾸기 (여러 곡도 한 번에, `Esc`로 취소) |
| 키보드 미디어 키 | 재생·일시정지, 이전·다음 곡 |

플레이어는 가장자리를 끌어 원하는 크기로 바꾸는 창입니다. 좁으면 위아래로, 넓으면(760 이상) 커버와 목록을 나란히 보여 줍니다. 자리와 크기는 기억하며, 설정의 `플레이어 위치 초기화`로 처음으로 되돌립니다. 최소화하거나 닫으면 트레이로 들어가고 재생은 계속됩니다(유튜브는 일시정지). `F11`은 최대화이고, 영상은 두 번 누르거나 `F11`을 누르면 전체 화면이 됩니다.

단축키: `Space` 재생·일시정지, `X`/`C`/`Z` 느리게·빠르게·원래 속도, `[` `]` `\` 구간 시작·끝·해제, `Enter` 선택한 곡 재생, `Delete` 목록에서 제거(파일은 지우지 않음), `Ctrl+←/→` 5초 이동,
`Ctrl+F` 찾기, `Ctrl+L` 가사, `Ctrl+V` 링크 추가, `Alt+↑/↓` 순서 바꾸기, `F11` 최대화·전체 화면, `Esc` 전체 화면 나가기. 곡을 우클릭하면 다음에 재생, 파일 위치 열기 등을 할 수 있습니다.

셔플, 반복, 예약 정지, 커버 색, 바 너비와 위치, 자동 실행, 파일 연결은 모두 톱니바퀴 버튼의 **설정**에 있습니다.

## 스트리밍

**스트리밍** 탭의 입력란 하나로 다음을 모두 합니다.

- **라디오:** 이름으로 찾거나 인기 방송국에서 고릅니다. 목록은 누구나 등록하는 [radio-browser.info](https://www.radio-browser.info)에서 가져오므로, 주소가 낡아 재생되지 않는 방송국도 있습니다.
- **방송 주소:** http(s) 주소(mp3, aac, HLS, pls, m3u)를 붙여넣습니다.
- **유튜브:** 영상이나 재생목록 링크를 붙여넣거나 끌어다 놓습니다. 유튜브의 공식 삽입 플레이어로 재생하므로 광고가 나올 수 있고, 창을 닫으면 멈춥니다. 다른 앱에서의 재생을 막아 둔 영상은 재생되지 않습니다. WebView2가 필요하며 Windows 11에는 들어 있습니다.

가사는 음악 파일과 이름이 같은 `.lrc` 파일을 먼저 찾고, 없으면 mp3(ID3v2.3/2.4)와 flac 파일에 저장된 가사를 씁니다. 인터넷에서 찾지는 않습니다.
시간이 있는 가사는 부르는 줄을 따라가며, 줄을 누르면 그 위치로 이동합니다.

## 탐색기 메뉴와 파일 연결

음악 파일이나 폴더를 우클릭하면 **모든 플레이어로 재생**, **모든 플레이어에서 다음에 재생**, **모든 플레이어 재생목록에 추가**가 나옵니다. 여러 개를 골라도 한 번에 추가됩니다.
Windows 11에서는 **추가 옵션 표시**(`Shift+F10`) 안에 있습니다.

| 버전 | 등록 |
| --- | --- |
| 설치본 | 설치할 때 등록하고 제거할 때 지웁니다. |
| 휴대용 | 설정의 **탐색기 메뉴와 파일 연결**을 켜면 등록하고, 끄면 지웁니다. |
| Store | Windows가 등록합니다. 메뉴는 모든 플레이어가 기본 플레이어인 형식의 파일에만 나오고, 폴더에는 나오지 않습니다. |

등록해도 기본 플레이어는 바뀌지 않습니다. 바꾸려면 설정의 **기본 플레이어로 설정**에서 Windows 설정에서 고릅니다.

## 지원 형식

| 종류 | 확장자 |
| --- | --- |
| 음악 | mp3, flac, wav, m4a, aac, wma, ogg, opus, oga, spx, m4b, m4r, mka, weba, ape, wv, tta, tak, mpc, shn, dsf, dff, aiff, aif, aifc, caf, au, snd, w64, rf64, voc, mp2, mpga, ac3, eac3, dts, amr, 3ga, ra |
| 영상 | mp4, m4v, mkv, webm, avi, mov, wmv, asf, flv, f4v, m2ts, mpg, mpeg, vob, 3gp, 3g2, ogv, rm, rmvb, divx (ts, mts는 직접 열 때만) |
| 재생목록 | m3u, m3u8, pls, cue, xspf, wpl |

Windows가 풀지 못하는 형식은 함께 들어 있는 FFmpeg가 풉니다. 추가 코덱은 필요 없습니다. DRM으로 보호된 파일과 midi, 트래커 음악은 재생하지 않습니다.

## 명령줄

`EveryPlayer.exe [파일·폴더·주소…] [--play-next | --add] [--play-pause] [--next] [--prev] [--show] [--exit]`

파일은 바로 재생합니다. `--play-next`는 현재 곡 다음에, `--add`는 목록 끝에 넣습니다. 이미 실행 중이면 실행 중인 플레이어로 명령이 전달됩니다.

## 설정

재생목록, 음량, 재생 위치, 바 위치는 `settings.json`에 저장됩니다. 설치본은 `%APPDATA%\EveryPlayer`,
휴대용은 실행 파일 옆(쓸 수 없으면 `%APPDATA%\EveryPlayer`)을 사용합니다. 오류는 같은 폴더의 `everyplayer.log`에 기록됩니다.

## 개인정보와 후원

앱은 개인정보를 수집하지 않으며, 자체 광고와 계정이 없습니다. 스트리밍을 쓸 때만 인터넷에 연결합니다. 자세한 내용은 [개인정보처리방침](https://blueriderx.github.io/EveryPlayer/privacy.html)에 있습니다.

마음에 드시면 커피 한 잔을 후원하실 수 있습니다 ☕ [카카오페이·토스 QR](https://blueriderx.github.io/EveryPlayer/#ko-support) · [카카오페이 링크(휴대폰)](https://qr.kakaopay.com/2810060111426499510029069c402730) · [Buy me a coffee](https://buymeacoffee.com/blueriderxm)

## 빌드

```powershell
dotnet test EveryPlayer.slnx -c Release
```

실제 음악 폴더, 라디오, 유튜브까지 화면 밖에서 무음으로 재생해 보는 테스트는 폴더를 정해 주면 돕니다.

```powershell
$env:EVERYPLAYER_LIVE = "D:\음악"; dotnet test tests\EveryPlayer.Tests -c Release --filter FullyQualifiedName~LiveTests
```

```powershell
dotnet publish src\EveryPlayer\EveryPlayer.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o dist
```

위 명령은 휴대용 실행 파일을 만듭니다. 설치 파일은 다음 명령으로 만듭니다. 버전은 `Directory.Build.props`의 `Version`을 바꿉니다.
파일 형식 아이콘은 `tools\make-file-icons.ps1`이 그립니다. 앱 문구는 `src\EveryPlayer\S.cs`, 설치 문구는 `installer\ko-KR.wxl`과 `installer\en-US.wxl`에 있습니다.

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

## Microsoft Store

`dist\store\EveryPlayer-<버전>.msix`를 만들어 파트너 센터(제품 ID `9N933W2KGWZT`)에 올립니다. 서명은 Store가 합니다. 한국어 이름은 `모든 플레이어`, 영어 이름은 `EveryPlayer`입니다. Windows SDK가 필요합니다.

```powershell
powershell -ExecutionPolicy Bypass -File store\build.ps1
```

등록 문구와 스크린샷은 `store\listing`에 있습니다. 스크린샷은 다음 명령으로 다시 만듭니다.

```powershell
$env:EVERYPLAYER_STORE_DIR = "$PWD\store\listing"; dotnet test tests\EveryPlayer.Tests --filter FullyQualifiedName~RenderTests
```

## 라이선스

이 저장소의 코드는 [MIT 라이선스](LICENSE)입니다. 아래 구성 요소에는 각자의 라이선스가 적용되며, 전문은 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)에 있습니다.

## 사용한 구성 요소

- [FFmpeg](https://ffmpeg.org) (LGPL 2.1 이상)
- [FFmpegInteropX](https://github.com/ffmpeginteropx/FFmpegInteropX) (Apache 2.0)
- [TagLib#](https://github.com/mono/taglib-sharp) (LGPL 2.1)
- [Microsoft WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) (BSD 3-Clause)

## 기여자

- [blueriderx](https://github.com/blueriderx)
- [Claude](https://claude.com/claude-code) (Anthropic의 AI)

---

<a id="english"></a>

# EveryPlayer

[한국어](#모든-플레이어-everyplayer) · **English**

A player for music, videos, internet radio and YouTube that you control right from the taskbar. For 64-bit Windows 10 (version 2004 or later) and Windows 11. Until 1.1.1 it was called TaskPlayer.

![EveryPlayer with its playlist open above the taskbar](docs/en-1-playlist-dark.jpg)

## Download

- **[Microsoft Store](https://apps.microsoft.com/detail/9N933W2KGWZT)**: the easiest way, without Windows warnings and with automatic updates.
- **[GitHub Releases](https://github.com/blueriderx/EveryPlayer/releases/latest)**: the files below.

| File | For |
| --- | --- |
| `EveryPlayer-Setup-<version>.msi` | Installer. Needs neither administrator rights nor .NET. If unsure, take this one. |
| `EveryPlayer-<version>-portable.exe` | Runs without installing. Needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64). |

- **First start:** the files from GitHub are not code-signed, so Windows SmartScreen may warn you. Choose **More info → Run anyway**.
- It installs to `%LOCALAPPDATA%\Programs\EveryPlayer` and adds an entry to the Start menu.
- Running a newer MSI closes the player and upgrades it. Your playlist and settings are kept. If TaskPlayer is installed, it is replaced and its playlist and settings are taken over.
- To uninstall: Windows Settings → Apps → Installed apps → EveryPlayer. The playlist and settings stay in `%APPDATA%\EveryPlayer`.
- The app and its installer are in Korean on Korean Windows and in English elsewhere. You can change the app's language in the settings at any time.

## How to use it

| Action | Result |
| --- | --- |
| ⏮ ▶ ⏭ on the taskbar player | Previous track / play or pause / next track |
| Rightmost button of the small taskbar player | Open files and play them at once |
| Click the title or cover on the taskbar player | Opens and closes the player window |
| Mouse wheel over the taskbar player | Volume |
| Drag the title sideways | Moves the player along the taskbar |
| Right-click the taskbar player or tray icon | Menu (playback, add files or folders, settings, exit) |
| Drop files, folders or links on either player | Adds them to the playlist |
| Right-click → Small taskbar player | Half the width: cover, title with progress bar, and buttons |
| Click the cover | Switches cover → bars → LED → waves → circle. The effects move with the sound, with the cover behind them |
| Button at the top right of the title (while the cover is shown) | Switches the effect behind the title: bars → LED → waves → off |
| Equalizer button in the title bar | 10 bands and 10 presets. Does not apply to YouTube |
| `1×` below the progress bar | Speed from 0.5 to 2 times, at the same pitch |
| `A-B` below the progress bar | Repeats a section: press at the start, at the end, and once more to stop |
| Heart next to a track | Adds it to or removes it from the favorites |
| `+` next to the playlists | New playlist. `F2` renames, `Delete` deletes |
| Right-click a track → Add to playlist | Adds the selected tracks to another playlist |
| Right-click a track → Edit tags | Saves title, artist, album, genre, year, number and cover to the file, also for several tracks at once |
| Menu → Open files | Plays the chosen files at once (`Add files` only adds them to the list) |
| Folders tab | Browse the folders on your PC and listen, independently of the playlist. `Enter` or a double-click opens or plays, `Backspace` or `Alt+↑` goes up |
| Drag tracks in the playlist | Changes their order, also several at once. `Esc` cancels |
| Keyboard media keys | Play, pause, previous and next |

Under **Settings** (the gear button):

| Setting | Result |
| --- | --- |
| Skip silence between tracks | Leaves out the silence at the beginning and end of music files |
| Same loudness for all tracks | Evens out tracks of different loudness. The files are not changed |
| Crossfade | Overlaps the end of a music file and the start of the next by 1 to 12 seconds |
| Let long titles flow | A title that does not fit on the taskbar player moves sideways while playing |
| Show file names instead of titles | Shows file names without the extension, except for streams and cue tracks |

Shuffle, repeat, the sleep timer, cover colors, the player's width and position, starting with Windows and the file types are there too.

Drag the edges of the player window to any size. When narrow, its parts are stacked; when wide (760 or more), the cover and the lists are side by side. It remembers its place and size; `Reset player position` puts it back. Minimizing or closing sends it to the tray and playback goes on (YouTube pauses).

Keyboard: `Space` play or pause, `X`/`C`/`Z` slower, faster, normal speed, `[` `]` `\` start, end and clear a section, `Enter` play the selected track, `Delete` remove from the list (the file is not deleted), `Ctrl+←/→` skip 5 seconds, `Ctrl+F` search, `Ctrl+L` lyrics, `Ctrl+V` add a link, `Alt+↑/↓` move a track, `F11` maximize or full screen, `Esc` leave full screen.

## Streaming

One box in the **Streaming** tab does it all.

- **Radio:** search by name or pick a popular station. The list comes from [radio-browser.info](https://www.radio-browser.info), where anyone can add stations, so some addresses may be out of date.
- **Stream address:** paste an http(s) address (mp3, aac, HLS, pls, m3u).
- **YouTube:** paste or drop a link to a video or playlist. It plays in YouTube's official embedded player, so ads may appear, and it stops when you close the window. Videos that may not be played in other apps do not play. Needs WebView2, which Windows 11 includes.

Lyrics come from a `.lrc` file with the same name as the music file, or else from the mp3 (ID3v2.3/2.4) or flac file itself. The app does not look for them on the internet. Timed lyrics follow the song, and clicking a line jumps to it.

## Explorer menu and file types

Right-click music files or folders for **Play with EveryPlayer**, **Play next in EveryPlayer** and **Add to EveryPlayer playlist**. On Windows 11 they are under **Show more options** (`Shift+F10`).

| Version | Registered |
| --- | --- |
| Installer | While installing; removed when you uninstall. |
| Portable | When you turn on **File Explorer menu and file types** in the settings; removed when you turn it off. |
| Store | By Windows. The menu appears only for files whose default player is EveryPlayer, and not for folders. |

This does not change your default player. To do that, use **Set as default player** in the settings.

## Supported formats

| Kind | Extensions |
| --- | --- |
| Music | mp3, flac, wav, m4a, aac, wma, ogg, opus, oga, spx, m4b, m4r, mka, weba, ape, wv, tta, tak, mpc, shn, dsf, dff, aiff, aif, aifc, caf, au, snd, w64, rf64, voc, mp2, mpga, ac3, eac3, dts, amr, 3ga, ra |
| Video | mp4, m4v, mkv, webm, avi, mov, wmv, asf, flv, f4v, m2ts, mpg, mpeg, vob, 3gp, 3g2, ogv, rm, rmvb, divx (ts and mts only when opened directly) |
| Playlists | m3u, m3u8, pls, cue, xspf, wpl |

Formats that Windows cannot decode are decoded by the included FFmpeg, so no extra codecs are needed. DRM-protected files, MIDI and tracker music do not play.

## Command line

`EveryPlayer.exe [files, folders, addresses…] [--play-next | --add] [--play-pause] [--next] [--prev] [--show] [--exit]`

Files play at once. `--play-next` puts them after the current track and `--add` at the end of the list. If the player is already running, it receives the command.

## Settings file

The playlist, volume and positions are saved in `settings.json`: in `%APPDATA%\EveryPlayer` for the installed version, and next to the program for the portable one (or in `%APPDATA%\EveryPlayer` if it cannot write there). Errors are logged to `everyplayer.log` in the same folder.

## Privacy and support

The app collects no personal information and has no ads or accounts of its own. It connects to the internet only for streaming. See the [privacy policy](https://blueriderx.github.io/EveryPlayer/privacy.html#en).

If you like it, you can [buy me a coffee ☕](https://buymeacoffee.com/blueriderxm).

## Build

Needs the .NET 10 SDK. The results go to the `dist` folder. The version is `Version` in `Directory.Build.props`.

```powershell
# Tests
dotnet test EveryPlayer.slnx -c Release

# Installer
powershell -ExecutionPolicy Bypass -File installer\build.ps1

# Portable version
dotnet publish src\EveryPlayer\EveryPlayer.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o dist

# Microsoft Store package (needs the Windows SDK; the Store signs it)
powershell -ExecutionPolicy Bypass -File store\build.ps1
```

## License

The code in this repository is under the [MIT License](LICENSE). The components below have their own licenses, printed in full in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

## Components

- [FFmpeg](https://ffmpeg.org) (LGPL 2.1 or later)
- [FFmpegInteropX](https://github.com/ffmpeginteropx/FFmpegInteropX) (Apache 2.0)
- [TagLib#](https://github.com/mono/taglib-sharp) (LGPL 2.1)
- [Microsoft WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) (BSD 3-Clause)

## Contributors

- [blueriderx](https://github.com/blueriderx)
- [Claude](https://claude.com/claude-code) (AI by Anthropic)
