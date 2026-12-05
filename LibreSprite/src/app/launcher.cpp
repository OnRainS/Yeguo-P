// Aseprite
// Copyright (C) 2001-2015  David Capello
//
// This program is free software; you can redistribute it and/or modify
// it under the terms of the GNU General Public License version 2 as
// published by the Free Software Foundation.

#ifdef HAVE_CONFIG_H
#include "config.h"
#endif

#include "app/launcher.h"

#include "base/exception.h"
#include "base/launcher.h"
#include "ui/alert.h"

namespace app {
namespace launcher {

void open_url(const std::string& url)
{
  open_file(url);
}

void open_file(const std::string& file)
{
  if (!base::launcher::open_file(file))
    ui::Alert::show("问题<<无法打开文件：<<%s||&关闭", file.c_str());
}

void open_folder(const std::string& file)
{
  if (!base::launcher::open_folder(file))
    ui::Alert::show("问题<<无法打开文件夹：<<%s||&关闭", file.c_str());
}

} // namespace launcher
} // namespace app
