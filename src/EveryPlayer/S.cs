using EveryPlayer.Core;

using System.Globalization;

namespace EveryPlayer;

/// <summary>
/// Every text the user sees: Korean when Windows is displayed in Korean, English everywhere else, or what the user chose.
/// XAML reads it through <see cref="Tr"/>, which follows a change at once.
/// </summary>
public static class S
{
    private static readonly bool WindowsIsKorean = IsKorean(CultureInfo.CurrentUICulture);
    private static bool _korean = WindowsIsKorean;

    internal static bool Korean
    {
        get => _korean;
        set
        {
            if (_korean != value)
            {
                _korean = value;
                Tr.Texts.Changed();
            }
        }
    }

    internal static void Use(Language language) => Korean = language == Language.Auto ? WindowsIsKorean : language == Language.Korean;

    public static string LanguageTitle => T("언어 (Language)", "Language");
    public static string LanguageAuto => T("Windows 설정", "Same as Windows");

    // Shared
    public static string AppName => T("모든 플레이어", "EveryPlayer");
    public static string Play => T("재생", "Play");
    public static string Pause => T("일시정지", "Pause");
    public static string Next => T("다음 곡", "Next");
    public static string Previous => T("이전 곡", "Previous");
    public static string Unplayable => T("재생할 수 없습니다", "Cannot play this");
    public static string RepeatOff => T("반복: 끔", "Repeat: off");
    public static string RepeatAll => T("반복: 전체", "Repeat: all");
    public static string RepeatOne => T("반복: 한 곡", "Repeat: one");

    public static string Off => T("끔", "Off");
    public static string All => T("전체", "All");
    public static string One => T("한 곡", "One");

    // Bar
    public static string BarEmpty => T("클릭하거나 음악 파일을 끌어다 놓으세요", "Click or drop music here");
    public static string BarHelp => T("클릭: 플레이어 · 휠: 음량 · 끌기: 위치 이동", "Click: player · Wheel: volume · Drag: move");

    // Playlist
    public static string NothingToPlay => T("재생할 곡이 없습니다", "Nothing to play");
    public static string PlayKey => T("재생 (Space)", "Play (Space)");
    public static string PauseKey => T("일시정지 (Space)", "Pause (Space)");
    public static string ShuffleOn => T("셔플: 켬", "Shuffle: on");
    public static string ShuffleOff => T("셔플: 끔", "Shuffle: off");
    public static string Mute => T("음소거", "Mute");
    public static string Unmute => T("음소거 해제", "Unmute");
    public static string DropHint => T("음악, 영상, 폴더나 유튜브 링크를\n여기에 끌어다 놓으세요", "Drop music, videos, folders\nor YouTube links here");
    public static string Menu => T("메뉴", "Menu");
    public static string CoverHint => T("눌러서 커버와 효과 화면 바꾸기", "Click to change between the cover and the effects");
    public static string CoverScreen => T("커버 화면", "Cover display");
    public static string EffectName(CoverEffect effect) => effect switch
    {
        CoverEffect.Bars => T("막대", "Bars"),
        CoverEffect.Led => "LED",
        CoverEffect.Wave => T("물결", "Wave"),
        CoverEffect.Ring => T("원", "Ring"),
        _ => T("커버", "Cover"),
    };

    public static string SkipSilence => T("곡 사이 무음 건너뛰기", "Skip silence between tracks");
    public static string SkipSilenceHelp => T("곡의 앞뒤에 있는 무음을 빼고 이어서 재생합니다", "Leaves out the silence at the beginning and the end of a track");
    public static string OpenIt => T("열기", "Open");
    public static string Equalizer => T("이퀄라이저", "Equalizer");
    public static string EqualizerHelp => T("막대를 두 번 누르면 0으로 돌아갑니다. 유튜브에는 적용되지 않습니다.", "Double-click a slider to set it to 0. YouTube is not affected.");
    public static string EqualizerPreset(string name) => name switch
    {
        "Flat" => T("기본", "Flat"),
        "Bass" => T("저음 강화", "Bass"),
        "Treble" => T("고음 강화", "Treble"),
        "Vocal" => T("보컬", "Vocal"),
        "Rock" => T("록", "Rock"),
        "Pop" => T("팝", "Pop"),
        "Jazz" => T("재즈", "Jazz"),
        "Classical" => T("클래식", "Classical"),
        "Dance" => T("댄스", "Dance"),
        _ => T("밤", "Night"),
    };

    public static string ShowFileNames => T("제목 대신 파일명 표시", "Show file names instead of titles");
    public static string ShowFileNamesHelp => T("확장자는 빼고 보여 줍니다. 인터넷과 cue 곡은 제목으로 나옵니다", "Without the extension. Streams and cue tracks keep their titles");

    public static string FlowingTitle => T("긴 제목 흐르게 하기", "Let long titles flow");
    public static string FlowingTitleHelp => T("다 들어가지 않는 제목이 재생 중에 옆으로 흐릅니다", "A title that does not fit moves sideways while playing");

    // Tags
    public static string EditTags => T("태그 편집", "Edit tags");
    public static string TagTitle => T("제목", "Title");
    public static string TagArtist => T("아티스트", "Artist");
    public static string TagAlbum => T("앨범", "Album");
    public static string TagAlbumArtist => T("앨범 아티스트", "Album artist");
    public static string TagGenre => T("장르", "Genre");
    public static string TagYear => T("연도", "Year");
    public static string TagNumber => T("트랙 번호", "Track number");
    public static string ChooseCover => T("커버 바꾸기", "Change cover");
    public static string RemoveCover => T("커버 빼기", "Remove cover");
    public static string NoCover => T("커버 없음", "No cover");
    public static string SeveralValues => T("(여러 값)", "(various)");
    public static string Pictures => T("그림 (jpg, png)", "Pictures (jpg, png)");
    public static string PictureUnusable => T("이 그림은 쓸 수 없습니다", "This picture cannot be used");
    public static string SaveTags => T("파일에 저장", "Save to file");
    public static string TagsSaving => T("저장하는 중…", "Saving…");
    public static string TagsNothing => T("바뀐 것이 없습니다", "Nothing has been changed");
    public static string TagsNumber => T("연도와 트랙 번호에는 숫자만 넣으세요", "Year and track number have to be numbers");
    public static string TagsUnreadable => T("태그를 읽을 수 없습니다", "The tags cannot be read");
    public static string TagsSaved(int n) => T(n == 1 ? "저장했습니다" : $"{n}곡에 저장했습니다", n == 1 ? "Saved" : $"Saved to {n} files");
    public static string TagsFailed(int n, string first) => T($"저장하지 못했습니다: {first}{(n > 1 ? $" 외 {n - 1}곡" : "")}. 다른 프로그램이 쓰고 있거나 읽기 전용일 수 있습니다", $"Could not be saved: {first}{(n > 1 ? $" and {n - 1} more" : "")}. The file may be in use or read-only");

    // Practice
    public static string Speed => T("재생 속도", "Playback speed");
    public static string SpeedHelp => T("재생 속도 (느리게 X, 빠르게 C, 원래대로 Z)\n휠을 굴려도 바뀌고, 음높이는 그대로입니다", "Playback speed (slower X, faster C, normal Z)\nThe wheel works too; the pitch stays the same");
    public static string Loop => T("구간 반복", "A-B repeat");
    public static string LoopOff => T("구간 반복: 누르면 여기가 시작점 A ( [ )", "A-B repeat: press to start the part here ( [ )");
    public static string LoopA(string a) => T($"시작 {a} · 누르면 여기가 끝점 B ( ] )", $"From {a} · press to end the part here ( ] )");
    public static string LoopOn(string a, string b) => T($"{a}~{b} 반복 중 · 누르면 해제 ( \\ )", $"Repeating {a}–{b} · press to stop ( \\ )");

    // Sound between tracks
    public static string Levelling => T("곡 간 음량 맞추기", "Same loudness for all tracks");
    public static string LevellingHelp => T("파일은 바꾸지 않고 재생할 때만 맞춥니다. 작게 녹음된 곡은 음량이 100%면 더 커지지 않습니다", "Only while playing; the files are not changed. Soft tracks cannot get louder when the volume is at 100%");
    public static string Crossfade => T("곡 이어 섞기 (크로스페이드)", "Crossfade");
    public static string CrossfadeHelp => T("끔. 음악 파일이 이어질 때 끝과 시작을 겹쳐 재생합니다", "Off. Blends the end of a music file with the start of the next");
    public static string CrossfadeFor(double seconds) => T($"{seconds:0}초 동안 겹쳐 재생합니다", $"Overlaps for {seconds:0} seconds");

    // Playlists
    public static string ListName(NamedList list) => list.Kind switch
    {
        ListKind.Main => T("기본 재생목록", "Main playlist"),
        ListKind.Favorites => T("즐겨찾기", "Favorites"),
        _ => list.Name,
    };

    public static string NewList => T("새 재생목록", "New playlist");
    public static string ListHelp => T("이름 바꾸기 F2, 삭제 Delete", "Rename F2, delete Delete");
    public static string Rename => T("이름 바꾸기 (F2)", "Rename (F2)");
    public static string DeleteList => T("재생목록 삭제", "Delete playlist");
    public static string DeleteListAsk(string name) => T($"재생목록 '{name}'을(를) 삭제할까요?\n음악 파일은 지워지지 않습니다.", $"Delete the playlist \"{name}\"?\nThe music files are not deleted.");
    public static string AddTo => T("다른 재생목록에 넣기", "Add to playlist");
    public static string Favorite => T("즐겨찾기", "Favorite");
    public static string FavoriteAdd => T("즐겨찾기에 넣기", "Add to favorites");
    public static string FavoriteRemove => T("즐겨찾기에서 빼기", "Remove from favorites");
    public static string NoFavorites => T("곡 옆의 하트를 누르면\n여기에 모입니다", "Tracks whose heart you press\nare collected here");
    public static string PlaceName(Place place) => place.Kind switch
    {
        PlaceKind.Music => T("음악", "Music"),
        PlaceKind.Videos => T("동영상", "Videos"),
        PlaceKind.Downloads => T("다운로드", "Downloads"),
        PlaceKind.Desktop => T("바탕 화면", "Desktop"),
        _ => place.Name,
    };

    public static string NoMusicHere => T("이 폴더에는 재생할 파일이 없습니다", "There is nothing to play in this folder");
    public static string ChooseList => T("재생목록 고르기", "Choose a playlist");
    public static string TitleEffect => T("제목 뒤 효과 바꾸기", "Change the effect behind the title");
    public static string TitleEffectNow(CoverEffect effect) => TitleEffect + ": " + effect switch
    {
        CoverEffect.Bars => T("막대", "bars"),
        CoverEffect.Led => "LED",
        CoverEffect.Wave => T("물결", "wave"),
        _ => T("끔", "off"),
    };

    public static string FolderTab => T("폴더", "Folders");
    public static string ThisPc => T("내 PC", "This PC");
    public static string FolderUp => T("상위 폴더 (Alt+↑)", "Up one folder (Alt+↑)");
    public static string SearchFolder => T("이 폴더에서 찾기", "Search this folder");
    public static string OpenFolder => T("열기", "Open");
    public static string AddToPlaylist => T("재생목록에 추가", "Add to the playlist");
    public static string AddFolderHere => T("이 폴더를 재생목록에 추가 (하위 폴더 포함)", "Add this folder to the playlist (with the folders in it)");
    public static string ShowInExplorer => T("탐색기에서 열기", "Open in Explorer");

    public static string OpenFiles => T("파일 열기", "Open files");
    public static string AddFiles => T("파일 추가", "Add files");
    public static string AddFolder => T("폴더 추가", "Add folder");
    public static string ClearHelp => T("재생목록 비우기", "Clear the playlist");

    public static string Search => T("재생목록에서 찾기 (Ctrl+F)", "Search the playlist (Ctrl+F)");
    public static string SearchIn(string folder) => T($"{folder}에서 찾기", $"Search {folder}");
    public static string Folders => T("폴더 목록", "Folders");
    public static string NoMatches => T("찾는 곡이 없습니다", "No matching tracks");
    public static string PlayNext => T("다음에 재생", "Play next");
    public static string MoveUp => T("위로 이동 (Alt+↑)", "Move up (Alt+↑)");
    public static string MoveDown => T("아래로 이동 (Alt+↓)", "Move down (Alt+↓)");
    public static string ShowFile => T("파일 위치 열기", "Open file location");
    public static string Remove => T("재생목록에서 제거 (Delete)", "Remove from playlist (Delete)");
    public static string ShowOnYouTube => T("유튜브에서 보기", "Watch on YouTube");
    public static string Playlist => T("재생목록", "Playlist");
    public static string Lyrics => T("가사", "Lyrics");
    public static string Streaming => T("스트리밍", "Streaming");
    public static string Position => T("재생 위치", "Position");
    public static string VolumeName => T("음량", "Volume");
    public static string Minimize => T("최소화", "Minimize");
    public static string Maximize => T("최대화", "Maximize");
    public static string Restore => T("이전 크기로", "Restore");
    public static string Close => T("닫기 (재생은 계속)", "Close (keeps playing)");
    public static string NoLyrics => T("가사가 없습니다", "No lyrics");
    public static string LyricsHelp => T("음악 파일과 이름이 같은 .lrc 파일이나\n파일에 저장된 가사를 보여 줍니다", "Shows an .lrc file with the same name as the\nmusic file, or the lyrics stored in the file");

    // Streaming
    public static string StreamHint => T("라디오 이름, 유튜브 링크, 방송 주소", "Station name, YouTube link or address");
    public static string StreamGo => T("찾기 또는 재생", "Search or play");
    public static string PopularStations => T("인기 라디오", "Popular stations");
    public static string Searching => T("찾는 중…", "Searching…");
    public static string NoStations => T("찾는 방송국이 없습니다", "No stations found");
    public static string StationsFailed => T("방송국 목록을 불러오지 못했습니다.\n인터넷 연결을 확인하세요", "The stations could not be loaded.\nCheck the internet connection");
    public static string AddToList => T("재생목록에 추가", "Add to playlist");
    public static string YouTubeSearch => T("유튜브에서 찾기", "Search on YouTube");
    public static string YouTubeSearchHelp => T("브라우저에서 찾은 영상의 링크를 창에 끌어다 놓거나 Ctrl+V로 붙여넣으세요",
        "Drag the link of a video from your browser onto this window, or paste it with Ctrl+V");
    public static string YouTubeBlocked => T("유튜브가 이 영상의 재생을 거부했습니다", "YouTube refuses to play this video here");

    // Settings
    public static string Settings => T("설정", "Settings");
    public static string Back => T("돌아가기 (Esc)", "Back (Esc)");
    public static string SectionPlayback => T("재생", "Playback");
    public static string SectionLook => T("화면", "Appearance");
    public static string SectionTaskbar => T("작업표시줄", "Taskbar");
    public static string AboutPage => T("앱 소개", "About this app");
    public static string PrivacyPage => T("개인정보처리방침", "Privacy policy");
    public static string Licenses => T("라이선스", "Licenses");
    public static string LicensesHelp => T("앱과 구성 요소의 라이선스 전문", "Of the app and its components, in full");
    public static string OpenPage => T("보기", "Open");
    public static string Coffee => T("☕ 커피 한 잔 후원하기", "☕ Support");
    public static string CoffeeHelp => T("휴대폰 카메라로 찍어 주세요", "If you like the app, you can buy me a coffee");
    public static string KakaoPay => T("카카오페이", "KakaoPay");
    public static string Toss => T("토스", "Toss");

    public static string SectionAbout => T("정보", "About");
    public static string Repeat => T("반복", "Repeat");
    public static string SleepTimer => T("예약 정지", "Sleep timer");
    public static string SleepHelp => T("정한 시간이 지나면 재생을 멈춥니다", "Pauses the music after a while");
    public static string SleepAtEnd => T("이 곡이 끝나면 멈춥니다", "Stops when this track ends");
    public static string EndOfTrack => T("곡 끝", "Track end");
    public static string CoverColors => T("커버 색으로 물들이기", "Colours from the cover");
    public static string CoverColorsHelp => T("끄면 Windows 강조색을 씁니다", "Off: the Windows accent colour");
    public static string BarSize => T("플레이어 크기", "Player size");
    public static string BarLarge => T("크게", "Large");
    public static string BarSmall => T("작게", "Small");
    public static string MakeBarSmall => T("작업표시줄 플레이어 작게", "Small taskbar player");
    public static string MakeBarLarge => T("작업표시줄 플레이어 크게", "Large taskbar player");
    public static string BarWidth => T("플레이어 너비 (작게는 이 절반)", "Player width (small: half of it)");
    public static string ResetBarHelp => T("작업표시줄 플레이어와 창을 처음 자리와 크기로", "The taskbar player and the window as they were at first");
    public static string Reset => T("초기화", "Reset");
    public static string SetDefaultHelp => T("Windows 설정에서 형식별로 고릅니다", "Per file type, in Windows Settings");
    public static string Choose => T("고르기", "Choose");
    public static string Credits => T("영상·음악 해독: FFmpeg (LGPL 2.1), FFmpegInteropX (Apache 2.0)\n태그 편집: TagLib# (LGPL 2.1)\n방송국 목록: radio-browser.info",
        "Decoding: FFmpeg (LGPL 2.1), FFmpegInteropX (Apache 2.0)\nTags: TagLib# (LGPL 2.1)\nStations: radio-browser.info");

    // Menu
    public static string OpenSettings => T("설정…", "Settings…");
    public static string SleepDone => T("예약한 시간이 되어 멈췄습니다", "Stopped by the sleep timer");
    public static string Shuffle => T("셔플", "Shuffle");
    public static string OpenPlayer => T("플레이어 열기", "Open player");
    public static string ShowBar => T("작업표시줄에 플레이어 표시", "Show player on the taskbar");
    public static string ResetBar => T("플레이어 위치 초기화", "Reset player position");
    public static string Autostart => T("Windows 시작 시 자동 실행", "Start with Windows");
    public static string ExplorerIntegration => T("탐색기 메뉴와 파일 연결", "File Explorer menu and file types");
    public static string SetDefault => T("기본 플레이어로 설정", "Set as default player");
    public static string Exit => T("종료", "Exit");

    // Explorer
    public static string ExplorerPlay => T("모든 플레이어로 재생", "Play with EveryPlayer");
    public static string ExplorerPlayNext => T("모든 플레이어에서 다음에 재생", "Play next in EveryPlayer");
    public static string ExplorerAdd => T("모든 플레이어 재생목록에 추가", "Add to EveryPlayer playlist");
    public static string AppDescription => T("작업표시줄에서 조작하는 음악·영상 플레이어", "Music and video player on the taskbar");

    // Dialogs and notices
    public static string MediaFiles => T("음악과 영상", "Music and video");
    public static string AllFiles => T("모든 파일", "All files");
    public static string AddFilesTitle => T("음악과 영상 파일 추가", "Add music and video files");
    public static string AddFolderTitle => T("폴더 추가", "Add folders");
    public static string NothingFound => T("재생할 수 있는 파일이 없습니다", "No playable files found");

    public static string Volume(double volume) => T($"음량 {volume * 100:0}%", $"Volume {volume * 100:0}%");

    public static string TrackCount(int count) => T($"{count}곡", count == 1 ? "1 track" : $"{count} tracks");

    public static string TracksAdded(int count) => T($"{count}곡 추가됨", count == 1 ? "1 track added" : $"{count} tracks added");

    public static string SleepIn(int minutes) => T($"{minutes}분 뒤에 멈춥니다", $"Pauses in {minutes} min");

    public static string Minutes(int minutes) => T($"{minutes}분", $"{minutes} min");

    public static string Pixels(int width) => T($"{width}픽셀", $"{width} pixels");

    public static string ExplorerIntegrationHelp(int count) => T($"우클릭 메뉴와 파일 형식 {count}개", $"Right-click entries and {count} file types");

    public static string TracksQueued(int count) => T($"{count}곡을 다음에 재생", count == 1 ? "1 track plays next" : $"{count} tracks play next");

    internal static bool IsKorean(CultureInfo culture) => culture.TwoLetterISOLanguageName == "ko";

    private static string T(string korean, string english) => Korean ? korean : english;
}

/// <summary>A text of <see cref="S"/> in XAML, by its name: {l:Tr Play}. It changes with the language.</summary>
public sealed class Tr : System.Windows.Data.Binding
{
    internal static readonly TextSource Texts = new();

    public Tr(string name)
        : base($"[{name}]")
    {
        _ = Texts[name]; // a name that does not exist is a mistake, not an empty text
        Source = Texts;
        Mode = System.Windows.Data.BindingMode.OneWay;
    }

    public sealed class TextSource : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public string this[string name] =>
            (string)(typeof(S).GetProperty(name) ?? throw new ArgumentException("no such text: " + name)).GetValue(null)!;

        internal void Changed() => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(System.Windows.Data.Binding.IndexerName));
    }
}
