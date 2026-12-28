import QtQuick
import QtTest
import ".." as Pets

Item {
  width: 720
  height: 600

  QtObject {
    id: fake
    property var preferences: ({ reduceMotion: false })
    property var petsByID: ({ test: { version: 2, sheet: "", custom: true } })
    function tr(text) { return text; }
    function petCells(id) { return null; }
    function petName(id) { return id; }
  }

  Pets.PetAnimationsPage {
    id: page
    anchors.fill: parent
    app: fake
    petID: "test"
  }

  TestCase {
    name: "PreviewGaze"
    when: windowShown

    function test_allDirections() {
      const toggle = findChild(page, "previewGaze");
      const sprite = findChild(page, "previewSprite");
      mouseClick(toggle);
      tryCompare(toggle, "checked", true);
      waitForRendering(page);
      // The outer circle crosses controls above and below the preview.
      for (const radius of [90, 185, 20]) {
        for (let i = 0; i < 16; i++) {
          const angle = i * Math.PI / 8;
          mouseMove(sprite, sprite.width / 2 + radius * Math.sin(angle),
            sprite.height / 2 - radius * Math.cos(angle));
          compare(sprite.cell.row, 9 + Math.floor(i / 8));
          compare(sprite.cell.column, i % 8);
        }
      }
      fake.preferences = { reduceMotion: true };
      compare(sprite.cell.row, 0);
      mouseClick(toggle);
      compare(toggle.checked, false);
    }
  }
}
