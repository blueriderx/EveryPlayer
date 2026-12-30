# Store 등록 문구

## 한국어 (ko-KR)

**이름**: 모든 플레이어

**설명**

모든 플레이어는 음악, 영상, 인터넷 라디오, 유튜브를 작업표시줄에서 바로 조작하는 플레이어입니다. 창을 띄우지 않고도 지금 재생 중인 곡을 보고, 재생하고, 다음 곡으로 넘기고, 음량을 조절할 수 있습니다.

작업표시줄의 플레이어를 클릭하면 플레이어 창이 열리고, 가장자리를 끌어 원하는 크기로 쓸 수 있습니다. 파일이나 폴더, 유튜브 링크를 끌어다 놓기만 하면 추가됩니다. 재생목록과 마지막 재생 위치는 자동으로 저장되어 다음에 이어서 들을 수 있습니다.

60가지가 넘는 파일 형식을 추가 코덱 없이 엽니다. 앱에는 광고도 계정도 없으며, 스트리밍을 쓸 때만 인터넷에 연결합니다. 유튜브는 유튜브의 삽입 플레이어로 재생되므로 유튜브 광고가 나올 수 있습니다.

**짧은 설명**: 음악, 영상, 라디오, 유튜브를 작업표시줄에서 바로 재생하는 플레이어.

**이번 버전의 새로운 기능** (1.1.2)

- 영상이나 게임을 전체화면으로 볼 때 작업표시줄 플레이어가 숨습니다.
- 자동으로 숨는 작업표시줄을 플레이어가 바로 따라갑니다.
- 설정의 정보 항목에서 라이선스를 볼 수 있습니다.

**제품 기능**
- 작업표시줄에서 재생, 일시정지, 이전 곡, 다음 곡
- 마우스 휠로 음량 조절
- 파일과 폴더를 끌어다 놓아 재생목록에 추가
- 셔플, 전체 반복, 한 곡 반복, 예약 정지
- 재생목록 검색, 끌어서 순서 바꾸기
- 여러 재생목록과 즐겨찾기
- 재생 속도 조절과 구간 반복
- 이퀄라이저, 곡 간 음량 맞추기, 크로스페이드
- 태그와 커버 편집
- 크기에 맞춰 배치가 바뀌는 플레이어 창
- 인터넷 라디오 검색과 유튜브 링크 재생
- PC에 있는 가사(.lrc, mp3·flac에 저장된 가사)를 노래에 맞춰 표시
- 키보드 미디어 키 지원
- 앨범 커버 색으로 물드는 화면, 라이트·다크 테마
- 마지막 곡과 재생 위치 기억
- mp3, flac, ogg, opus, ape, dsf, mp4, mkv, webm, avi 등 지원

**검색어**: 음악 플레이어, 동영상 플레이어, 인터넷 라디오, 작업표시줄, flac

## English (en-US)

**Name**: EveryPlayer

**Description**

EveryPlayer plays music, videos, internet radio and YouTube, and lives on your taskbar. See what is playing, play or pause, skip tracks and change the volume without opening a window.

Click the player on the taskbar to open its window, and drag the edges to any size you like. Drop files, folders or YouTube links on it to add them. Your playlist and last position are saved automatically, so you can pick up where you left off.

It opens more than 60 file types without extra codecs. The app has no ads and no accounts, and connects to the internet only for streaming. YouTube videos play in YouTube's embedded player, which may show YouTube's ads.

**Short description**: Music, videos, radio and YouTube, controlled right from your taskbar.

**What's new in this version** (1.1.2)

- The player on the taskbar hides while a video or game is shown full screen.
- The player moves together with a taskbar that hides automatically.
- The licenses can be read in the settings, under About.

**Product features**
- Play, pause, previous and next from the taskbar
- Change the volume with the mouse wheel
- Drag and drop files and folders into the playlist
- Shuffle, repeat all, repeat one and a sleep timer
- Search the playlist and drag tracks into order
- Several playlists and favorites
- Playback speed and A-B repeat
- Equalizer, equal loudness and crossfade
- Edit tags and covers
- A player window that rearranges itself to fit its size
- Find internet radio stations and play YouTube links
- Follows along with lyrics on your PC (.lrc files, or stored in mp3 and flac files)
- Works with keyboard media keys
- Takes on the colors of the album cover, in light and dark
- Remembers the last track and position
- Plays mp3, flac, ogg, opus, ape, dsf, mp4, mkv, webm, avi and more

**Search terms**: music player, video player, internet radio, taskbar, flac

## 인증 참고 사항 (runFullTrust 사용 이유)

EveryPlayer is a WPF desktop app packaged as MSIX. It needs runFullTrust because it is a Win32 (.NET) application that places its player window over the Windows taskbar, shows a notification area icon and plays files chosen by the user. It uses the network only for streaming (a public radio directory, the stations, and YouTube's embedded player in WebView2) and collects no data. To test: start the app, right-click the player on the taskbar, choose "Add files…" and pick any mp3.
