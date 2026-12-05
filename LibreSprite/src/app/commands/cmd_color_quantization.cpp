// Aseprite
// Copyright (C) 2001-2016  David Capello
//
// This program is free software; you can redistribute it and/or modify
// it under the terms of the GNU General Public License version 2 as
// published by the Free Software Foundation.

#ifdef HAVE_CONFIG_H
#include "config.h"
#endif

#include "app/app.h"
#include "app/cmd/set_palette.h"
#include "app/commands/command.h"
#include "app/commands/params.h"
#include "app/yeguo_dialogs.h"
#include "app/console.h"
#include "app/context.h"
#include "app/context_access.h"
#include "app/job.h"
#include "app/modules/palettes.h"
#include "app/pref/preferences.h"
#include "app/transaction.h"
#include "app/ui/color_bar.h"
#include "app/ui_context.h"
#include "doc/palette.h"
#include "doc/sprite.h"
#include "render/quantization.h"
#include "ui/manager.h"

#include "palette_from_sprite.xml.h"

#include <memory>

namespace app {

class ColorQuantizationCommand : public Command {
public:
  ColorQuantizationCommand();
  Command* clone() const override { return new ColorQuantizationCommand(*this); }

protected:
  void onLoadParams(const Params& params) override;
  bool onEnabled(Context* context) override;
  void onExecute(Context* context) override;
private:
  bool m_useParams = false;
  int m_mode = 0;
  int m_ncolors = 256;
  bool m_withAlpha = true;
  int m_rangeStart = 1;
  int m_rangeEnd = 1;
};

class ColorQuantizationJob : public Job,
                             public render::PaletteOptimizerDelegate {
public:
  ColorQuantizationJob(Sprite* sprite, bool withAlpha, Palette& palette)
    : Job("Creating Palette")
    , m_sprite(sprite)
    , m_withAlpha(withAlpha)
    , m_palette(palette) {
  }

private:

  void onJob() override {
    render::create_palette_from_sprite(
      m_sprite, 0, m_sprite->lastFrame(),
      m_withAlpha, &m_palette, this);
  }

  bool onPaletteOptimizerContinue() override {
    return !isCanceled();
  }

  void onPaletteOptimizerProgress(double progress) override {
    jobProgress(progress);
  }

  Sprite* m_sprite;
  bool m_withAlpha;
  Palette& m_palette;
};

ColorQuantizationCommand::ColorQuantizationCommand()
  : Command("ColorQuantization",
            "从当前精灵图生成调色板（颜色量化）",
            CmdRecordableFlag)
{
}

void ColorQuantizationCommand::onLoadParams(const Params& params)
{
  const std::string mode = params.get("mode");
  const std::string ncolors = params.get("ncolors");
  const std::string alpha = params.get("alpha");
  const std::string rangeStart = params.get("range-start");
  const std::string rangeEnd = params.get("range-end");
  m_useParams = !mode.empty() && !ncolors.empty() && !alpha.empty() &&
                !rangeStart.empty() && !rangeEnd.empty();
  if (m_useParams) {
    m_mode = MID(0, std::strtol(mode.c_str(), nullptr, 10), 2);
    m_ncolors = MID(1, std::strtol(ncolors.c_str(), nullptr, 10), 65535);
    m_withAlpha = (alpha == "true");
    m_rangeStart = MAX(1, std::strtol(rangeStart.c_str(), nullptr, 10));
    m_rangeEnd = MAX(m_rangeStart, std::strtol(rangeEnd.c_str(), nullptr, 10));
  }
}

bool ColorQuantizationCommand::onEnabled(Context* context)
{
  return context->checkFlags(ContextFlags::ActiveDocumentIsWritable);
}

void ColorQuantizationCommand::onExecute(Context* context)
{
  try {
    app::gen::PaletteFromSprite window;
    PalettePicks entries;

    Sprite* sprite;
    frame_t frame;
    Palette* curPalette;
    {
      ContextReader reader(context);
      Site site = context->activeSite();
      sprite = site.sprite();
      frame = site.frame();
      curPalette = sprite->palette(frame);

      const bool prefAlpha = App::instance()->preferences().quantization.withAlpha();

      if (m_useParams) {
        window.newPalette()->setSelected(m_mode == 0);
        window.currentPalette()->setSelected(m_mode == 1);
        window.currentRange()->setSelected(m_mode == 2);
        window.alphaChannel()->setSelected(m_withAlpha);
        window.ncolors()->setTextf("%d", m_ncolors);

        entries = PalettePicks(curPalette->size());
        if (m_mode == 1)
          entries.all();
        else if (m_mode == 2) {
          const int first = MID(1, m_rangeStart, curPalette->size())-1;
          const int last = MID(first+1, m_rangeEnd, curPalette->size())-1;
          for (int i=first; i<=last; ++i)
            entries[i] = true;
        }
      }
      else {
        window.newPalette()->setSelected(true);
        window.alphaChannel()->setSelected(prefAlpha);
        window.ncolors()->setText("256");

        ColorBar::instance()->getPaletteView()->getSelectedEntries(entries);
        if (entries.picks() > 1) {
          window.currentRange()->setTextf(
            "%s，%d 色",
            window.currentRange()->text().c_str(),
            entries.picks());
        }
        else
          window.currentRange()->setEnabled(false);

        window.currentPalette()->setTextf(
          "%s，%d 色",
          window.currentPalette()->text().c_str(),
          curPalette->size());
      }
    }

    if (!m_useParams) {
      window.openWindowInForeground();
      if (window.closer() != window.ok())
        return;
    }

    bool withAlpha = window.alphaChannel()->isSelected();
    App::instance()->preferences().quantization.withAlpha(withAlpha);

    bool createPal = false;
    if (window.newPalette()->isSelected()) {
      int n = window.ncolors()->textInt();
      n = MAX(1, n);
      entries = PalettePicks(n);
      entries.all();
      createPal = true;
    }
    else if (window.currentPalette()->isSelected()) {
      entries.all();
    }
    if (entries.picks() == 0)
      return;

    auto tmpPalette = Palette::create(entries.picks());
    tmpPalette->setFrame(frame);
    ColorQuantizationJob job(sprite, withAlpha, *tmpPalette);
    job.startJob();
    job.waitJob();
    if (job.isCanceled())
      return;

    auto newPalette = createPal ? tmpPalette.get() : get_current_palette();

    if (createPal) {
      entries = PalettePicks(newPalette->size());
      entries.all();
    }

    int i = 0, j = 0;
    for (bool state : entries) {
      if (state)
        newPalette->setEntry(i, tmpPalette->getEntry(j++));
      ++i;
    }

    if (*curPalette != *newPalette) {
      ContextWriter writer(UIContext::instance(), 500);
      Transaction transaction(writer.context(), "颜色量化", ModifyDocument);
      transaction.execute(new cmd::SetPalette(sprite, frame, *newPalette));
      transaction.commit();

      set_current_palette(newPalette, false);
      ui::Manager::getDefault()->invalidate();
    }
  }
  catch (base::Exception& e) {
    Console::showException(e);
  }
}

Command* CommandFactory::createColorQuantizationCommand()
{
  return new ColorQuantizationCommand;
}

} // namespace app
