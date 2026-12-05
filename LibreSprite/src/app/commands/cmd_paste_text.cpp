// Aseprite    | Copyright (C) 2001-2016  David Capello
// LibreSprite | Copyright (C)      2021  LibreSprite contributors
//
// This program is free software; you can redistribute it and/or modify
// it under the terms of the GNU General Public License version 2 as
// published by the Free Software Foundation.

#ifdef HAVE_CONFIG_H
#include "config.h"
#endif

#include "app/app.h"
#include "app/commands/command.h"
#include "app/commands/params.h"
#include "app/console.h"
#include "app/context.h"
#include "app/file_selector.h"
#include "app/modules/editors.h"
#include "app/pref/preferences.h"
#include "app/yeguo_dialogs.h"
#include "app/ui/drop_down_button.h"
#include "app/ui/editor/editor.h"
#include "app/ui/font_popup.h"
#include "app/util/freetype_utils.h"
#include "base/bind.h"
#include "base/path.h"
#include "base/string.h"
#include "doc/image.h"
#include "doc/image_ref.h"
#include "render/quantization.h"
#include "she/system.h"
#include "she/font.h"
#include "paste_text.xml.h"

#include <memory>

namespace app {

static std::string last_text_used;

class PasteTextCommand : public Command {
public:
  PasteTextCommand();
  Command* clone() const override { return new PasteTextCommand(*this); }

protected:
  void onLoadParams(const Params& params) override;
  bool onEnabled(Context* ctx) override;
  void onExecute(Context* ctx) override;

private:
  bool m_useParams = false;
  std::string m_face;
  std::string m_text;
  std::string m_color;
  int m_size = 12;
  bool m_antialias = true;
};

PasteTextCommand::PasteTextCommand()
  : Command("PasteText",
            "插入文字",
            CmdUIOnlyFlag)
{
}

void PasteTextCommand::onLoadParams(const Params& params)
{
  m_useParams = params.has_param("face") || params.has_param("text") || params.has_param("size") ||
                params.has_param("antialias") || params.has_param("color");
  if (!m_useParams)
    return;

  m_face = params.get("face");
  m_text = params.get("text");
  m_color = params.get("color");
  m_size = MID(1, params.get_as<int>("size"), 999);
  m_antialias = params.get_as<bool>("antialias");
}

bool PasteTextCommand::onEnabled(Context* ctx)
{
  return ctx->checkFlags(ContextFlags::ActiveDocumentIsWritable | ContextFlags::ActiveLayerIsEditable);
}

class PasteTextWindow : public app::gen::PasteText {
public:
  PasteTextWindow(const std::string& face, int size,
                  bool antialias,
                  const app::Color& color) {
    this->antialias()->setSelected(antialias);
    if (!face.empty())
      setFontFace(face);
    ok()->setEnabled(!m_face.empty());
    if (!m_face.empty())
      updateFontFaceButton();

    fontSize()->setTextf("%d", size);
    fontFace()->Click.connect(base::Bind<void>(&PasteTextWindow::onSelectFontFile, this));
    fontFace()->DropDownClick.connect(base::Bind<void>(&PasteTextWindow::onSelectSystemFont, this));
    fontColor()->setColor(color);
    this->antialias()->Click.connect([this](ui::Event&){onChangeAntialias();});
  }

  std::string faceValue() const {
    return m_face;
  }

  int sizeValue() const {
    int size = fontSize()->textInt();
    size = MID(1, size, 5000);
    return size;
  }

private:
  void updateFontFaceButton() {
    fontFace()->mainButton()
      ->setTextf("选择字体：%s",
                 base::get_file_title(m_face).c_str());
  }

  void onSelectFontFile() {
    std::string face = show_file_selector(
      "选择 TrueType/OpenType 字体",
      m_face,
      "ttf,otf",
      FileSelectorType::Open,
      nullptr);

    if (!face.empty()) {
      setFontFace(face);
    }
  }

  void setFontFace(const std::string& face) {
    if (face == m_face)
      return;

    m_face = face;
    ok()->setEnabled(true);
    updateFontFaceButton();

    m_font.reset(she::instance()->loadTrueTypeFont(face.c_str(), 12));
    if (m_font)
      m_font->setAntialias(antialias()->isSelected());

    userText()->resetFont(m_font);
    userText()->invalidate();
  }

  void onChangeAntialias() {
    if (m_font) {
      m_font->setAntialias(antialias()->isSelected());
      userText()->invalidate();
    }
  }

  void onSelectSystemFont() {
    if (!m_fontPopup) {
      try {
        m_fontPopup.reset(new FontPopup());
        m_fontPopup->Load.connect(&PasteTextWindow::setFontFace, this);
        m_fontPopup->Close.connect(base::Bind<void>(&PasteTextWindow::onCloseFontPopup, this));
      }
      catch (const std::exception& ex) {
        Console::showException(ex);
        return;
      }
    }

    if (!m_fontPopup->isVisible()) {
      gfx::Rect bounds = fontFace()->bounds();
      m_fontPopup->showPopup(
        gfx::Rect(bounds.x, bounds.y+bounds.h,
                  ui::display_w()/2, ui::display_h()/2));
    }
    else {
      m_fontPopup->closeWindow(NULL);
    }
  }

  void onCloseFontPopup() {
    fontFace()->dropDown()->requestFocus();
  }

  std::shared_ptr<she::Font> m_font;
  std::string m_face;
  std::unique_ptr<FontPopup> m_fontPopup;
};

void PasteTextCommand::onExecute(Context* ctx)
{
  Editor* editor = current_editor;
  if (editor == NULL)
    return;

  Preferences& pref = Preferences::instance();
  bool antialias = pref.textTool.antialias();
  std::string faceName = pref.textTool.fontFace();
  std::string text = last_text_used;
  int size = MID(1, pref.textTool.fontSize(), 999);
  app::Color appColor = pref.colorBar.fgColor();

  if (m_useParams) {
    faceName = m_face;
    text = m_text;
    size = MID(1, m_size, 999);
    antialias = m_antialias;
    if (!m_color.empty())
      appColor = app::Color::fromString(m_color);
    if (faceName.empty() || text.empty())
      return;
  }
  else {
    PasteTextWindow window(faceName, size, antialias, appColor);
    window.userText()->setText(last_text_used);
    window.openWindowInForeground();
    if (window.closer() != window.ok())
      return;

    text = window.userText()->text();
    antialias = window.antialias()->isSelected();
    faceName = window.faceValue();
    size = MID(1, window.sizeValue(), 999);
    appColor = window.fontColor()->getColor();
  }

  last_text_used = text;
  pref.textTool.fontFace(faceName);
  pref.textTool.fontSize(size);
  pref.textTool.antialias(antialias);

  try {
    doc::color_t color = doc::rgba(appColor.getRed(),
                                   appColor.getGreen(),
                                   appColor.getBlue(),
                                   appColor.getAlpha());

    doc::ImageRef image(render_text(faceName, size, text, color, antialias));
    if (image) {
      Sprite* sprite = editor->sprite();
      if (image->pixelFormat() != sprite->pixelFormat()) {
        RgbMap* rgbmap = sprite->rgbMap(editor->frame());
        image.reset(
          render::convert_pixel_format(
            image.get(), NULL, sprite->pixelFormat(),
            DitheringMethod::NONE, rgbmap, sprite->palette(editor->frame()),
            false, 0));
      }

      editor->pasteImage(image.get());
    }
  }
  catch (const std::exception& ex) {
    if (m_useParams)
      throw;
    ui::Alert::show(PACKAGE
                    "<<%s"
                    "||确定", ex.what());
  }
}

Command* CommandFactory::createPasteTextCommand()
{
  return new PasteTextCommand;
}

} // namespace app
