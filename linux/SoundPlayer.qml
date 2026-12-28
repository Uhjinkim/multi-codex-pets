import QtMultimedia
import QtQuick
import "logic.js" as Logic

/// Plays one random playable file.
MediaPlayer {
  id: player
  property real volume: 1
  property var remaining: []
  signal finished()

  audioOutput: AudioOutput { volume: player.volume }

  function playAny(urls) {
    remaining = Logic.shuffled(urls);
    next();
  }
  function next() {
    stop();
    source = "";
    if (!remaining.length) return finished();
    const [url, ...others] = remaining;
    remaining = others;
    source = url;
    play();
  }
  function cancel() {
    remaining = [];
    stop();
    source = "";
  }
  /// Runs after the status signal, so a newer request wins.
  function advance() {
    if (mediaStatus === MediaPlayer.EndOfMedia) remaining = [];
    if (mediaStatus === MediaPlayer.EndOfMedia || mediaStatus === MediaPlayer.InvalidMedia) next();
  }
  onMediaStatusChanged: Qt.callLater(advance)
}
