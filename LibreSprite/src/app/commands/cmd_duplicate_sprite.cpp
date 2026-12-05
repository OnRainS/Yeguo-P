// Aseprite
// Copyright (C) 2001-2015  David Capello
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
#include "app/yeguo_dialogs.h"
#include "app/context_access.h"
#include "app/ini_file.h"
#include "app/modules/editors.h"
#include "app/ui_context.h"
#include "base/path.h"
#include "doc/sprite.h"
#include "ui/ui.h"

#include "duplicate_sprite.xml.h"

#include <cstdio>

namespace app {

using namespace ui;

class DuplicateSpriteCommand : public Command {
public:
  DuplicateSpriteCommand();
  Command* clone() const override { return new DuplicateSpriteCommand(*this); }

protected:
  void onLoadParams(const Params& params) override;
  bool onEnabled(Context* context) override;
  void onExecute(Context* context) override;
private:
  bool m_useParams = false;
  bool m_flatten = false;
  std::string m_name;
};

DuplicateSpriteCommand::DuplicateSpriteCommand()
  : Command("DuplicateSprite",
            "复制精灵图",
            CmdUIOnlyFlag)
{
}

void DuplicateSpriteCommand::onLoadParams(const Params& params)
{
  m_name = params.get("name");
  const std::string flatten = params.get("flatten");
  m_useParams = !m_name.empty() && !flatten.empty();
  m_flatten = (flatten == "true");
}

bool DuplicateSpriteCommand::onEnabled(Context* context)
{
  return context->checkFlags(ContextFlags::ActiveDocumentIsReadable);
}

void DuplicateSpriteCommand::onExecute(Context* context)
{
  const ContextReader reader(context);
  const Document* document = reader.document();

  std::string fn = document->filename();
  std::string ext = base::get_file_extension(fn);
  const bool defaultFlatten = get_config_bool("DuplicateSprite", "Flatten", false);

  if (m_useParams) {
    set_config_bool("DuplicateSprite", "Flatten", m_flatten);
    Document* docCopy = document->duplicate(m_flatten ? DuplicateWithFlattenLayers : DuplicateExactCopy);
    docCopy->setFilename(m_name.c_str());
    docCopy->setContext(context);
    return;
  }

  // Load the original standalone window.
  app::gen::DuplicateSprite window;
  window.srcName()->setText(base::get_file_name(fn));
  window.dstName()->setText(base::get_file_title(fn) +
    " 副本" + (!ext.empty() ? "." + ext: ""));

  if (defaultFlatten)
    window.flatten()->setSelected(true);

  // Open the window
  window.openWindowInForeground();

  if (window.closer() == window.ok()) {
    set_config_bool("DuplicateSprite", "Flatten", window.flatten()->isSelected());

    // Make a copy of the document
    Document* docCopy;
    if (window.flatten()->isSelected())
      docCopy = document->duplicate(DuplicateWithFlattenLayers);
    else
      docCopy = document->duplicate(DuplicateExactCopy);

    docCopy->setFilename(window.dstName()->text().c_str());
    docCopy->setContext(context);
  }
}

Command* CommandFactory::createDuplicateSpriteCommand()
{
  return new DuplicateSpriteCommand;
}

} // namespace app
