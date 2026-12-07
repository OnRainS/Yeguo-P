// YeGuo editor integration for LibreSprite source build.
// GPL-2.0, like LibreSprite's application code. Enabled only for an explicit
// YEGUO_SESSION_DIR; normal standalone and batch sessions are unchanged.
#pragma once
#include "app/app.h"
#include "app/app_menus.h"
#include "app/ui/app_menuitem.h"
#include "app/ui/keyboard_shortcuts.h"
#include "app/ui/color_bar.h"
#include "app/tools/tool.h"
#include "app/tools/freehand_algorithm.h"
#include "app/tools/rotation_algorithm.h"
#include "doc/palette.h"
#include "doc/cel.h"
#include "doc/cels_range.h"
#include "doc/primitives.h"
#include "app/color_utils.h"
#include "ui/accelerator.h"
#include <iomanip>
#include <map>
#include <algorithm>
#include "app/color.h"
#include "app/commands/command.h"
#include "app/commands/commands.h"
#include "app/document_access.h"
#include "app/context_access.h"
#include "app/transaction.h"
#include "app/cmd/set_layer_opacity.h"
#include "app/cmd/set_layer_name.h"
#include "app/cmd/set_layer_blend_mode.h"
#include "app/cmd/set_frame_duration.h"
#include "app/cmd/set_palette.h"
#include "app/cmd/set_cel_opacity.h"
#include "app/cmd/set_user_data.h"
#include "app/cmd/set_frame_tag_name.h"
#include "app/cmd/set_frame_tag_range.h"
#include "app/cmd/set_frame_tag_color.h"
#include "app/cmd/set_frame_tag_anidir.h"
#include "app/cmd/add_frame_tag.h"
#include "ui/view.h"
#include "ui/system.h"
#include "app/document_undo.h"
#include "app/cmd.h"
#include "app/cmd_sequence.h"
#include "undo/undo_state.h"
#include "app/file/file.h"
#include "app/pref/preferences.h"
#include "app/tools/active_tool.h"
#include "app/tools/tool_box.h"
#include "app/ui/editor/editor.h"
#include "app/ui/main_window.h"
#include "app/ui_context.h"
#include "doc/image.h"
#include "doc/layer.h"
#include "doc/user_data.h"
#include "doc/layers_range.h"
#include "doc/sprite.h"
#include "render/render.h"
#include "render/zoom.h"
#include "ui/timer.h"
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <memory>
#include <vector>
#include <thread>
#include <chrono>
#include <type_traits>
#include "app/ui/context_bar.h"
#include "app/ui/palette_view.h"
#include "app/brush_slot.h"
#include "app/document_api.h"
#include "app/document_range_ops.h"
#include "app/modules/palettes.h"
#include "app/modules/gui.h"
#include "app/file/palette_file.h"
#include "app/commands/cmd_set_palette.h"
#include "app/resource_finder.h"
#include "doc/mask.h"
#include "app/commands/filters/filter_manager_impl.h"
#include "app/commands/filters/convolution_matrix_stock.h"
#include "filters/median_filter.h"
#include "filters/convolution_matrix.h"
#include "filters/convolution_matrix_filter.h"
#include "filters/color_curve.h"
#include "filters/color_curve_filter.h"
#include "filters/invert_color_filter.h"
#include "filters/target.h"
#include "app/ui/timeline.h"
#include "app/ui/input_chain.h"
#include "app/ui/document_view.h"
#include "app/ui/home_view.h"
#include "app/ui/workspace.h"
#include "app/ui/tabs.h"
#include "doc/frame_tag.h"
#include "doc/frame_tags.h"

namespace app {
class YeGuoBridge final : public ui::Timer {
    std::filesystem::path root;
    std::vector<std::string> names;
    std::vector<doc::ObjectId> paintLayerIds;
    std::string lastRequest, reply, error, pinnedProject;
    const undo::UndoState* lastState = nullptr;
    Document* lastDocument = nullptr;
    doc::ObjectId sessionDocumentId = 0;
    uint64_t revision = 0;
    Document* previewLastDocument = nullptr;
    const undo::UndoState* previewLastState = nullptr;
    frame_t previewLastFrame = frame_t(-1);
    frame_t previewFrame = frame_t(-1);
    bool previewPlaying = false;
    bool previewLastPlaying = false;
    std::chrono::steady_clock::time_point previewNextFrameAt{};
    bool first = true, busy = false, live = true, embedded = true;
    bool closingWorkspace = false;
    int fastTickCount = 4; // 50ms command checks, 250ms normal UI/preview refresh
    bool paletteEditorCanImplant = false;
    std::chrono::steady_clock::time_point paletteEditorLastChange{};

    struct EditStamp { const undo::UndoState* state = nullptr; uint64_t generation = 0; };
    std::map<doc::ObjectId, EditStamp> editStamps;
    uint64_t editGeneration(Document* document) {
        auto& stamp=editStamps[document->id()];
        auto state=document->undoHistory()->currentState();
        if (!stamp.generation || stamp.state!=state) { stamp.state=state; ++stamp.generation; }
        return stamp.generation;
    }
    void commitGenerated(UIContext* ctx, const std::string& arg) {
        unsigned long targetId=0,layerId=0; uint64_t expected=0; std::string job,extra;
        std::istringstream args(arg);
        if(!(args>>targetId>>expected>>layerId>>job) || (args>>extra) || job.size()!=32 || job.find_first_not_of("0123456789abcdef")!=std::string::npos)
            throw std::runtime_error("Invalid Pyxel request");
        // Exactly one immutable, complete package in this session. Request replay is harmless.
        auto receipt=root/("pyxel-"+job+".receipt");
        if(std::filesystem::exists(receipt)) return;
        std::ifstream input(root/("pyxel-"+job+".bin"),std::ios::binary);
        char magic[8]; input.read(magic,8);
        auto integer=[&]()->uint32_t { unsigned char b[4]={}; input.read(reinterpret_cast<char*>(b),4); if(!input)throw std::runtime_error("Truncated Pyxel package"); return uint32_t(b[0])|(uint32_t(b[1])<<8)|(uint32_t(b[2])<<16)|(uint32_t(b[3])<<24); };
        if(!input || std::string(magic,8)!="YGPX0001") throw std::runtime_error("Invalid Pyxel package");
        auto w=integer(),h=integer(),count=integer(),duration=integer();
        if(w<1||w>512||h<1||h>512||count<1||count>64||duration<10||duration>65535)throw std::runtime_error("Invalid Pyxel dimensions");
        std::vector<doc::ImageRef> images;
        std::vector<unsigned char> bytes(size_t(w)*h*4);
        for(uint32_t f=0;f<count;++f) {
            input.read(reinterpret_cast<char*>(bytes.data()),bytes.size());
            if(!input)throw std::runtime_error("Truncated Pyxel pixels");
            doc::ImageRef image(doc::Image::create(IMAGE_RGB,w,h));
            for(uint32_t y=0;y<h;++y)for(uint32_t x=0;x<w;++x){auto p=&bytes[(size_t(y)*w+x)*4];doc::put_pixel(image.get(),x,y,doc::rgba(p[0],p[1],p[2],p[3]));}
            images.push_back(image);
        }
        if(input.peek()!=std::char_traits<char>::eof())throw std::runtime_error("Unexpected Pyxel trailing data");
        auto sourceLines=lines(root/("pyxel-"+job+".source"));
        if(sourceLines.size()!=1)throw std::runtime_error("Missing Pyxel source association");
        std::string association="yeguo-pyxel/1\n"+decodeHex(sourceLines[0],"Invalid Pyxel source path");
        Document* document=ctx->activeDocument(); doc::LayerImage* target=nullptr;
        if(targetId) {
            if(!document || document->id()!=targetId || editGeneration(document)!=expected)throw std::runtime_error("Pyxel: document changed; create a new code project to keep your edits");
            if(document->sprite()->pixelFormat()!=IMAGE_RGB || document->sprite()->width()!=int(w) || document->sprite()->height()!=int(h) || document->sprite()->totalFrames()!=frame_t(count))throw std::runtime_error("Pyxel: dimensions or frame count changed; create a new code project");
            for(auto layer:document->sprite()->layers())if(layer->id()==layerId && layer->isImage())target=static_cast<doc::LayerImage*>(layer);
            if(!target || !target->isEditable() || target->userData().text().find("yeguo-pyxel/1\n")!=0)throw std::runtime_error("Pyxel generated layer was removed or locked");
        }
        else {
            if(expected || layerId)throw std::runtime_error("Invalid new Pyxel document target");
            std::unique_ptr<doc::Sprite> sprite(doc::Sprite::createBasicSprite(IMAGE_RGB,w,h,16));
            std::unique_ptr<Document> created(new Document(sprite.get()));sprite.release();
            created->setFilename("Pyxel-"+job.substr(0,8)); created->setContext(ctx); document=created.release();
        }
        {
            ContextWriter writer(ctx);
            if(writer.document()!=document)throw std::runtime_error("Pyxel document context unavailable");
            Transaction transaction(ctx,"Pyxel Generate Animation");
            auto sprite=document->sprite(); DocumentApi api=document->getApi(transaction);
            if(!target)target=static_cast<doc::LayerImage*>(sprite->folder()->getFirstLayer());
            api.addEmptyFramesTo(sprite,frame_t(count-1));
            for(uint32_t f=0;f<count;++f) { api.clearCel(target,frame_t(f)); api.addCel(target,frame_t(f),images[f]); api.setFrameDuration(sprite,frame_t(f),duration); }
            doc::UserData data=target->userData(); data.setText(association);
            transaction.execute(new cmd::SetUserData(target,data));
            transaction.execute(new cmd::SetLayerName(target,"Pyxel · Code"));
            transaction.commit();
        }
        if(auto editor=ctx->activeEditor()){editor->setLayer(target);editor->setFrame(frame_t(0));}
        update_screen_for_document(document);
        atomic(receipt,std::to_string(document->id())+"\n"+std::to_string(target->id())+"\n"+std::to_string(editGeneration(document))+"\n");
    }

    struct MenuCommand { std::string id; Params params; };
    std::vector<MenuCommand> menuCommands;
    std::string lastInterface;
    frame_t lastFrame = frame_t(-1);
    static std::string quote(const std::string& value) {
        std::string out = "\"";
        for (unsigned char c : value) {
            if (c == '\\' || c == '"') { out += '\\'; out += c; }
            else if (c == '\n') out += "\\n";
            else if (c == '\r') out += "\\r";
            else if (c == '\t') out += "\\t";
            else if (c >= 32) out += c;
        }
        return out + "\"";
    }
    static std::string hex(int r, int g, int b) {
        std::ostringstream out; out << '#' << std::hex << std::setfill('0') << std::setw(2) << r << std::setw(2) << g << std::setw(2) << b;
        return out.str();
    }
    static std::string decodeHex(const std::string& value, const char* errorText) {
        if (value.empty() || value.size()%2) throw std::runtime_error(errorText);
        auto digit=[](char c)->int { if(c>='0'&&c<='9')return c-'0'; if(c>='A'&&c<='F')return c-'A'+10; if(c>='a'&&c<='f')return c-'a'+10; return -1; };
        std::string out; out.reserve(value.size()/2);
        for(size_t i=0;i<value.size();i+=2) { int hi=digit(value[i]),lo=digit(value[i+1]); if(hi<0||lo<0) throw std::runtime_error(errorText); out.push_back(char((hi<<4)|lo)); }
        return out;
    }
    static int channelTarget(int code) {
        switch (code) {
            case 0: return TARGET_ALL_CHANNELS;
            case 1: return TARGET_RED_CHANNEL | TARGET_GREEN_CHANNEL | TARGET_BLUE_CHANNEL | TARGET_GRAY_CHANNEL;
            case 2: return TARGET_RED_CHANNEL;
            case 3: return TARGET_GREEN_CHANNEL;
            case 4: return TARGET_BLUE_CHANNEL;
            case 5: return TARGET_ALPHA_CHANNEL;
            case 6: return TARGET_GRAY_CHANNEL;
            default: throw std::runtime_error("Invalid filter channel target");
        }
    }
    static void saveKeyboardShortcuts() {
        ResourceFinder rf;
        rf.includeUserDir("user.aseprite-keys");
        KeyboardShortcuts::instance()->exportFile(rf.getFirstOrCreateDefault());
    }
    std::string menuJson(ui::Menu* menu, UIContext* ctx) {
        std::string out = "["; bool comma = false;
        if (menu) for (auto child : menu->children()) {
            if (comma) out += ','; comma = true;
            auto item = dynamic_cast<ui::MenuItem*>(child);
            if (!item) { out += "{\"separator\":true}"; continue; }
            auto appItem = dynamic_cast<AppMenuItem*>(item);
            auto cmd = appItem ? appItem->getCommand() : nullptr;
            int token = -1; bool enabled = item->isEnabled(), checked = false;
            Params menuParams=appItem ? appItem->getParams() : Params();
            bool defaultParams=std::all_of(menuParams.begin(),menuParams.end(),[](const Params::Map::value_type& value) { return value.second.empty(); });
            if (cmd) {
                auto found = std::find_if(menuCommands.begin(),menuCommands.end(),[&](const MenuCommand& entry) { return entry.id == cmd->id() && entry.params == menuParams; });
                token = int(found-menuCommands.begin());
                if (found == menuCommands.end()) menuCommands.push_back({cmd->id(),menuParams});
                cmd->loadParams(menuParams); enabled = cmd->isEnabled(ctx); checked = cmd->isChecked(ctx);
            }
            std::string shortcut;
            if (appItem && appItem->key() && !appItem->key()->accels().empty()) shortcut = appItem->key()->accels().front().toString();
            out += "{\"id\":" + quote(cmd ? cmd->id() : "") + ",\"default\":" + (defaultParams ? "true" : "false") + ",\"text\":" + quote(item->text()) + ",\"token\":" + std::to_string(token) + ",\"enabled\":" + (enabled ? "true" : "false") +
                ",\"checked\":" + (checked ? "true" : "false") + ",\"shortcut\":" + quote(shortcut) + ",\"children\":" + menuJson(item->getSubmenu(),ctx) + "}";
        }
        return out + "]";
    }
    std::string settingsJson(UIContext* ctx) {
        auto& g=App::instance()->preferences(); auto& t=g.tool(App::instance()->activeToolManager()->selectedTool()); auto& d=g.document(ctx->activeDocument());
        std::string out="{";
        out+="\"brush-pattern\":"+std::to_string(int(g.brush.pattern()))+",";
        out+="\"brush-shape\":"+std::to_string(int(t.brush.type()));
        out+=",\"brush-angle\":"+std::to_string(int(t.brush.angle()));
        out+=",\"ink\":"+std::to_string(int(t.ink()));
        out+=",\"filled\":"+std::to_string(int(t.filled()));
        out+=",\"filled-preview\":"+std::to_string(int(t.filledPreview()));
        out+=",\"spray-width\":"+std::to_string(int(t.spray.width()));
        out+=",\"spray-speed\":"+std::to_string(int(t.spray.speed()));
        out+=",\"fill-reference\":"+std::to_string(int(t.floodfill.referTo()));
        out+=",\"fill-grid\":"+std::to_string(int(t.floodfill.stopAtGrid()));
        out+=",\"eye-sample\":"+std::to_string(int(g.eyedropper.sample()));
        out+=",\"eye-channel\":"+std::to_string(int(g.eyedropper.channel()));
        out+=",\"auto-layer\":"+std::to_string(int(g.editor.autoSelectLayer()));
        out+=",\"selection-mode\":"+std::to_string(int(g.selection.mode()));
        out+=",\"selection-opaque\":"+std::to_string(int(g.selection.opaque()));
        out+=",\"selection-auto-opaque\":"+std::to_string(int(g.selection.autoOpaque()));
        out+=",\"pivot-visible\":"+std::to_string(int(g.selection.pivotVisibility()));
        out+=",\"pivot-position\":"+std::to_string(int(g.selection.pivotPosition()));
        out+=",\"symmetry-enabled\":"+std::to_string(int(g.symmetryMode.enabled()));
        out+=",\"symmetry-mode\":"+std::to_string(int(d.symmetry.mode()));
        out+=",\"symmetry-x\":"+std::to_string(int(d.symmetry.xAxis()));
        out+=",\"symmetry-y\":"+std::to_string(int(d.symmetry.yAxis()));
        out+=",\"onion-prev\":"+std::to_string(int(d.onionskin.prevFrames()));
        out+=",\"onion-next\":"+std::to_string(int(d.onionskin.nextFrames()));
        out+=",\"onion-opacity\":"+std::to_string(int(d.onionskin.opacityBase()));
        out+=",\"onion-step\":"+std::to_string(int(d.onionskin.opacityStep()));
        out+=",\"onion-type\":"+std::to_string(int(d.onionskin.type()));
        out+=",\"onion-layer\":"+std::to_string(int(d.onionskin.currentLayer()));
        out+=",\"onion-loop\":"+std::to_string(int(d.onionskin.loopTag()));
        out+=",\"onion-position\":"+std::to_string(int(d.onionskin.position()));
        out+=",\"grid-visible\":"+std::to_string(int(d.show.grid()));
        out+=",\"grid-snap\":"+std::to_string(int(d.grid.snap()));
        out+=",\"grid-opacity\":"+std::to_string(int(d.grid.opacity()));
        out+=",\"pixel-grid-opacity\":"+std::to_string(int(d.pixelGrid.opacity()));
        out+=",\"pixel-grid-auto\":"+std::to_string(int(d.pixelGrid.autoOpacity()));
        out+=",\"tiled\":"+std::to_string(int(d.tiled.mode()));
        out+=",\"background-size\":"+std::to_string(int(d.bg.type()));
        out+=",\"background-zoom\":"+std::to_string(int(d.bg.zoom()));
        out+=",\"right-click\":"+std::to_string(int(g.editor.rightClickMode()));
        out+=",\"rewind-stop\":"+std::to_string(int(g.general.rewindOnStop()));
        out+=",\"play-once\":"+std::to_string(int(g.editor.playOnce()));
        out+=",\"color-selector\":"+std::to_string(int(g.colorBar.selector()));
        out+=",\"color-wheel-discrete\":"+std::to_string(int(g.colorBar.discreteWheel()));
        out+=",\"color-wheel-model\":"+std::to_string(int(g.colorBar.wheelModel()));
        out+=",\"color-wheel-harmony\":"+std::to_string(int(g.colorBar.harmony()));
        out+=",\"grid-x\":"+std::to_string(int(d.grid.bounds().x));
        out+=",\"grid-y\":"+std::to_string(int(d.grid.bounds().y));
        out+=",\"grid-w\":"+std::to_string(int(d.grid.bounds().w));
        out+=",\"grid-h\":"+std::to_string(int(d.grid.bounds().h));
        return out+"}";
    }
    void setSetting(UIContext* ctx,const std::string& argument) {
        auto& g=App::instance()->preferences(); auto& t=g.tool(App::instance()->activeToolManager()->selectedTool()); auto& d=g.document(ctx->activeDocument());
        auto split=argument.find('='); if(split==std::string::npos) throw std::runtime_error("Invalid setting");
        auto key=argument.substr(0,split); int value=std::stoi(argument.substr(split+1));
        if (key=="brush-pattern") { if(value<0 || value>2) throw std::runtime_error("Invalid brush pattern"); g.brush.pattern(static_cast<doc::BrushPattern>(value)); }
        else if (key=="brush-shape") { if(value<0 || value>2) throw std::runtime_error("Setting outside allowed range"); t.brush.type(static_cast<std::decay_t<decltype(t.brush.type())>>(value)); }
        else if (key=="brush-angle") { if(value<0 || value>180) throw std::runtime_error("Setting outside allowed range"); t.brush.angle(static_cast<std::decay_t<decltype(t.brush.angle())>>(value)); }
        else if (key=="ink") { if(value<0 || value>4) throw std::runtime_error("Setting outside allowed range"); App::instance()->contextBar()->setInkType(static_cast<tools::InkType>(value)); }
        else if (key=="filled") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); t.filled(static_cast<std::decay_t<decltype(t.filled())>>(value)); }
        else if (key=="filled-preview") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); t.filledPreview(static_cast<std::decay_t<decltype(t.filledPreview())>>(value)); }
        else if (key=="spray-width") { if(value<1 || value>128) throw std::runtime_error("Setting outside allowed range"); t.spray.width(static_cast<std::decay_t<decltype(t.spray.width())>>(value)); }
        else if (key=="spray-speed") { if(value<1 || value>100) throw std::runtime_error("Setting outside allowed range"); t.spray.speed(static_cast<std::decay_t<decltype(t.spray.speed())>>(value)); }
        else if (key=="fill-reference") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); t.floodfill.referTo(static_cast<std::decay_t<decltype(t.floodfill.referTo())>>(value)); }
        else if (key=="fill-grid") { if(value<0 || value>2) throw std::runtime_error("Setting outside allowed range"); t.floodfill.stopAtGrid(static_cast<std::decay_t<decltype(t.floodfill.stopAtGrid())>>(value)); }
        else if (key=="eye-sample") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.eyedropper.sample(static_cast<std::decay_t<decltype(g.eyedropper.sample())>>(value)); }
        else if (key=="eye-channel") { if(value<0 || value>9) throw std::runtime_error("Setting outside allowed range"); g.eyedropper.channel(static_cast<std::decay_t<decltype(g.eyedropper.channel())>>(value)); }
        else if (key=="auto-layer") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.editor.autoSelectLayer(static_cast<std::decay_t<decltype(g.editor.autoSelectLayer())>>(value)); }
        else if (key=="selection-mode") { if(value<0 || value>2) throw std::runtime_error("Setting outside allowed range"); g.selection.mode(static_cast<std::decay_t<decltype(g.selection.mode())>>(value)); }
        else if (key=="color-selector") { if(value<1 || value>4) throw std::runtime_error("Setting outside allowed range"); ColorBar::instance()->setColorSelector(static_cast<ColorBar::ColorSelector>(value)); }
        else if (key=="color-wheel-discrete") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.colorBar.discreteWheel(value!=0); }
        else if (key=="color-wheel-model") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.colorBar.wheelModel(value); }
        else if (key=="color-wheel-harmony") { if(value<0 || value>7) throw std::runtime_error("Setting outside allowed range"); g.colorBar.harmony(value); }
        else if (key=="selection-opaque") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.selection.opaque(static_cast<std::decay_t<decltype(g.selection.opaque())>>(value)); }
        else if (key=="selection-auto-opaque") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.selection.autoOpaque(static_cast<std::decay_t<decltype(g.selection.autoOpaque())>>(value)); }
        else if (key=="pivot-visible") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.selection.pivotVisibility(static_cast<std::decay_t<decltype(g.selection.pivotVisibility())>>(value)); }
        else if (key=="pivot-position") { if(value<0 || value>8) throw std::runtime_error("Setting outside allowed range"); g.selection.pivotPosition(static_cast<std::decay_t<decltype(g.selection.pivotPosition())>>(value)); }
        else if (key=="symmetry-enabled") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.symmetryMode.enabled(static_cast<std::decay_t<decltype(g.symmetryMode.enabled())>>(value)); }
        else if (key=="symmetry-mode") { if(value<0 || value>32) throw std::runtime_error("Setting outside allowed range"); d.symmetry.mode(static_cast<std::decay_t<decltype(d.symmetry.mode())>>(value)); }
        else if (key=="symmetry-x") { if(value<0 || value>4096) throw std::runtime_error("Setting outside allowed range"); d.symmetry.xAxis(static_cast<std::decay_t<decltype(d.symmetry.xAxis())>>(value)); }
        else if (key=="symmetry-y") { if(value<0 || value>4096) throw std::runtime_error("Setting outside allowed range"); d.symmetry.yAxis(static_cast<std::decay_t<decltype(d.symmetry.yAxis())>>(value)); }
        else if (key=="onion-prev") { if(value<0 || value>64) throw std::runtime_error("Setting outside allowed range"); d.onionskin.prevFrames(static_cast<std::decay_t<decltype(d.onionskin.prevFrames())>>(value)); }
        else if (key=="onion-next") { if(value<0 || value>64) throw std::runtime_error("Setting outside allowed range"); d.onionskin.nextFrames(static_cast<std::decay_t<decltype(d.onionskin.nextFrames())>>(value)); }
        else if (key=="onion-opacity") { if(value<0 || value>255) throw std::runtime_error("Setting outside allowed range"); d.onionskin.opacityBase(static_cast<std::decay_t<decltype(d.onionskin.opacityBase())>>(value)); }
        else if (key=="onion-step") { if(value<0 || value>255) throw std::runtime_error("Setting outside allowed range"); d.onionskin.opacityStep(static_cast<std::decay_t<decltype(d.onionskin.opacityStep())>>(value)); }
        else if (key=="onion-type") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.onionskin.type(static_cast<std::decay_t<decltype(d.onionskin.type())>>(value)); }
        else if (key=="onion-layer") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.onionskin.currentLayer(static_cast<std::decay_t<decltype(d.onionskin.currentLayer())>>(value)); }
        else if (key=="onion-loop") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.onionskin.loopTag(static_cast<std::decay_t<decltype(d.onionskin.loopTag())>>(value)); }
        else if (key=="onion-position") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.onionskin.position(static_cast<std::decay_t<decltype(d.onionskin.position())>>(value)); }
        else if (key=="grid-visible") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.show.grid(static_cast<std::decay_t<decltype(d.show.grid())>>(value)); }
        else if (key=="grid-snap") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.grid.snap(static_cast<std::decay_t<decltype(d.grid.snap())>>(value)); }
        else if (key=="grid-opacity") { if(value<0 || value>255) throw std::runtime_error("Setting outside allowed range"); d.grid.opacity(static_cast<std::decay_t<decltype(d.grid.opacity())>>(value)); }
        else if (key=="pixel-grid-opacity") { if(value<0 || value>255) throw std::runtime_error("Setting outside allowed range"); d.pixelGrid.opacity(static_cast<std::decay_t<decltype(d.pixelGrid.opacity())>>(value)); }
        else if (key=="pixel-grid-auto") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.pixelGrid.autoOpacity(static_cast<std::decay_t<decltype(d.pixelGrid.autoOpacity())>>(value)); }
        else if (key=="tiled") { if(value<0 || value>3) throw std::runtime_error("Setting outside allowed range"); d.tiled.mode(static_cast<std::decay_t<decltype(d.tiled.mode())>>(value)); }
        else if (key=="background-size") { if(value<0 || value>3) throw std::runtime_error("Setting outside allowed range"); d.bg.type(static_cast<std::decay_t<decltype(d.bg.type())>>(value)); }
        else if (key=="background-zoom") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); d.bg.zoom(static_cast<std::decay_t<decltype(d.bg.zoom())>>(value)); }
        else if (key=="right-click") { if(value<0 || value>3) throw std::runtime_error("Setting outside allowed range"); g.editor.rightClickMode(static_cast<std::decay_t<decltype(g.editor.rightClickMode())>>(value)); }
        else if (key=="rewind-stop") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.general.rewindOnStop(static_cast<std::decay_t<decltype(g.general.rewindOnStop())>>(value)); }
        else if (key=="play-once") { if(value<0 || value>1) throw std::runtime_error("Setting outside allowed range"); g.editor.playOnce(static_cast<std::decay_t<decltype(g.editor.playOnce())>>(value)); }
        else if (key=="grid-x") { if(value<0 || value>4096) throw std::runtime_error("Setting outside allowed range"); auto bounds=d.grid.bounds(); bounds.x=value; d.grid.bounds(bounds); }
        else if (key=="grid-y") { if(value<0 || value>4096) throw std::runtime_error("Setting outside allowed range"); auto bounds=d.grid.bounds(); bounds.y=value; d.grid.bounds(bounds); }
        else if (key=="grid-w") { if(value<1 || value>4096) throw std::runtime_error("Setting outside allowed range"); auto bounds=d.grid.bounds(); bounds.w=value; d.grid.bounds(bounds); }
        else if (key=="grid-h") { if(value<1 || value>4096) throw std::runtime_error("Setting outside allowed range"); auto bounds=d.grid.bounds(); bounds.h=value; d.grid.bounds(bounds); }
        else throw std::runtime_error("Unknown setting");
        if(key=="brush-shape" || key=="brush-angle") App::instance()->contextBar()->discardActiveBrush();
        if (ctx->activeEditor()) ctx->activeEditor()->invalidate();
    }
    void interfaceState(UIContext* ctx) {
        ctx->updateFlags();
        auto menus=AppMenus::instance();
        auto menu = menuJson(menus->getRootMenu(),ctx);
        std::string contextMenus="{";
        contextMenus+="\"palette\":"+menuJson(menus->getPalettePopupMenu(),ctx)+",\"ink\":"+menuJson(menus->getInkPopupMenu(),ctx);
        contextMenus+=",\"frame\":"+menuJson(menus->getFramePopupMenu(),ctx)+",\"cel\":"+menuJson(menus->getCelPopupMenu(),ctx);
        contextMenus+=",\"layer\":"+menuJson(menus->getLayerPopupMenu(),ctx)+",\"tag\":"+menuJson(menus->getFrameTagPopupMenu(),ctx)+",\"document\":"+menuJson(menus->getDocumentTabPopupMenu(),ctx)+"}";
        auto selected = App::instance()->activeToolManager()->selectedTool();
        auto& pref = App::instance()->preferences().tool(selected);
        auto color = ColorBar::instance()->getFgColor();
        auto& docPref = App::instance()->preferences().document(ctx->activeDocument());
        bool selection=ctx->activeDocument() && ctx->activeDocument()->isMaskVisible();
        gfx::Rect selectionBounds;
        if (selection) selectionBounds=ctx->activeDocument()->mask()->bounds();
        std::string out = "{\"contextMenus\":"+contextMenus+",\"settings\":"+settingsJson(ctx)+",\"menu\":" + menu + ",\"tool\":" + quote(selected->getId()) +
            ",\"size\":" + std::to_string(pref.brush.size()) + ",\"opacity\":" + std::to_string(pref.opacity()) +
            ",\"rotationAlgorithm\":" + std::to_string(int(App::instance()->preferences().selection.rotationAlgorithm())) + ",\"selection\":" + (selection ? "true" : "false") + ",\"selectionBounds\":[" + (selection ? std::to_string(selectionBounds.x)+","+std::to_string(selectionBounds.y)+","+std::to_string(selectionBounds.w)+","+std::to_string(selectionBounds.h) : "") + "]" +
            ",\"pixelPerfect\":" + (pref.freehandAlgorithm()==tools::FreehandAlgorithm::PIXEL_PERFECT ? "true" : "false") +
            ",\"tolerance\":" + std::to_string(pref.tolerance()) + ",\"contiguous\":" + (pref.contiguous() ? "true" : "false") +
            ",\"pixelGrid\":" + (docPref.show.pixelGrid() ? "true" : "false") + ",\"onionSkin\":" + (docPref.onionskin.active() ? "true" : "false") + ",\"grid\":{\"x\":" + std::to_string(docPref.grid.bounds().x) + ",\"y\":" + std::to_string(docPref.grid.bounds().y) + ",\"width\":" + std::to_string(docPref.grid.bounds().w) + ",\"height\":" + std::to_string(docPref.grid.bounds().h) + ",\"visible\":" + (docPref.show.grid() ? "true" : "false") + "}" +
            ",\"color\":" + quote(hex(color.getRed(),color.getGreen(),color.getBlue())) + ",\"layers\":[";
        auto editor = ctx->activeEditor(); auto doc = ctx->activeDocument();
        bool comma = false; int index = 0;
        if (doc) for (auto layer : doc->sprite()->layers()) {
            if (comma) out += ','; comma = true;
            int binding = -1;
            if (doc->filename()==pinnedProject) { auto found=std::find(paintLayerIds.begin(),paintLayerIds.end(),layer->id()); if (found!=paintLayerIds.end()) binding=int(found-paintLayerIds.begin()); }
            out += "{\"id\":" + std::to_string(layer->id()) + ",\"binding\":" + std::to_string(binding) + ",\"index\":" + std::to_string(index++) + ",\"name\":" + quote(layer->name()) +
                ",\"visible\":" + (layer->isVisible()?"true":"false") + ",\"editable\":" + (layer->isEditable()?"true":"false") +
                ",\"opacity\":" + std::to_string(layer->isImage() ? static_cast<doc::LayerImage*>(layer)->opacity() : 255) +
                ",\"blend\":" + std::to_string(layer->isImage() ? int(static_cast<doc::LayerImage*>(layer)->blendMode()) : 0) +
                ",\"background\":" + (layer->isBackground()?"true":"false") +
                ",\"userDataText\":" + quote(layer->userData().text()) +
                ",\"userDataColor\":" + std::to_string(layer->userData().color()) +
                ",\"active\":" + (editor && editor->layer()==layer?"true":"false") + "}";
        }
        out += "],\"canvasStatus\":";
        if (editor && doc) {
            const auto spritePos = editor->screenToEditor(ui::get_mouse_position());
            const auto* sprite = doc->sprite();
            const auto gridBounds = editor->docPref().grid.bounds();
            const bool gridVisible = editor->docPref().show.grid();
            const bool inside = spritePos.x >= 0 && spritePos.y >= 0 &&
                spritePos.x < sprite->width() && spritePos.y < sprite->height();
            int gridColumn = 0, gridRow = 0;
            if (gridVisible && gridBounds.w > 0 && gridBounds.h > 0) {
                gridColumn = (spritePos.x - (gridBounds.x % gridBounds.w)) / gridBounds.w;
                gridRow = (spritePos.y - (gridBounds.y % gridBounds.h)) / gridBounds.h;
            }
            out += "{\"x\":" + std::to_string(spritePos.x) +
                ",\"y\":" + std::to_string(spritePos.y) +
                ",\"inside\":" + (inside ? "true" : "false") +
                ",\"gridVisible\":" + (gridVisible ? "true" : "false") +
                ",\"gridColumn\":" + std::to_string(gridColumn) +
                ",\"gridRow\":" + std::to_string(gridRow) + "}";
        }
        else out += "null";
        std::shared_ptr<doc::Cel> activeCel;
        out += ",\"celUserData\":";
        if(editor && editor->layer() && editor->layer()->isImage()) {
            activeCel=static_cast<doc::LayerImage*>(editor->layer())->cel(editor->frame());
            if(activeCel) { const auto& userData=activeCel->data()->userData(); out+="{\"text\":"+quote(userData.text())+",\"color\":"+std::to_string(userData.color())+"}"; }
            else out+="null";
        }
        else out+="null";
        out += ",\"celProperties\":";
        if(editor && doc && editor->layer() && editor->layer()->isImage()) {
            auto range=App::instance()->timeline()->range();
            int celCount=0, backgroundCount=0;
            if(activeCel && (!range.enabled() || (range.frames()==1 && range.layers()==1))) {
                celCount=1;
                backgroundCount=activeCel->layer()->isBackground() ? 1 : 0;
            }
            else if(range.enabled()) {
                for(auto selectedCel:doc->sprite()->uniqueCels(range.frameBegin(),range.frameEnd())) {
                    if(range.inRange(doc->sprite()->layerToIndex(selectedCel->layer()))) {
                        ++celCount;
                        if(selectedCel->layer()->isBackground()) ++backgroundCount;
                    }
                }
            }
            out += "{\"count\":"+std::to_string(celCount)+
                ",\"backgroundCount\":"+std::to_string(backgroundCount)+
                ",\"hasCel\":"+(activeCel ? "true" : "false")+
                ",\"opacity\":"+std::to_string(activeCel ? activeCel->opacity() : 255)+
                ",\"opacityEnabled\":"+((celCount>0 && backgroundCount<celCount) ? "true" : "false")+
                ",\"userDataEnabled\":"+(celCount>0 ? "true" : "false")+"}";
        }
        else out+="null";
        out += ",\"tools\":["; comma = false;
        for (auto tool : *App::instance()->toolBox()) {
            if (comma) out += ','; comma = true;
            out += "{\"id\":" + quote(tool->getId()) + ",\"text\":" + quote(tool->getText()) + "}";
        }
        out += "],\"shortcuts\":["; comma = false; int shortcutIndex=0;
        for (auto key : *KeyboardShortcuts::instance()) {
            if (comma) out += ','; comma = true;
            std::string type, target;
            switch(key->type()) {
                case KeyType::Command: type="command"; target=key->command() ? key->command()->id() : ""; break;
                case KeyType::Tool: type="tool"; target=key->tool() ? key->tool()->getId() : ""; break;
                case KeyType::Quicktool: type="quicktool"; target=key->tool() ? key->tool()->getId() : ""; break;
                case KeyType::Action: type="action"; target=base::convert_to<std::string>(key->action()); break;
            }
            out += "{\"index\":"+std::to_string(shortcutIndex++)+",\"type\":"+quote(type)+",\"target\":"+quote(target)+",\"text\":"+quote(key->triggerString())+",\"context\":"+std::to_string(int(key->keycontext()))+",\"original\":[";
            bool originalComma=false; for(const auto& accel:key->origAccels()){ if(originalComma)out+=','; originalComma=true; out+=quote(accel.toString()); }
            out += "],\"shortcuts\":[";
            bool accelComma=false; for(const auto& accel:key->accels()){ if(accelComma)out+=','; accelComma=true; out+=quote(accel.toString()); }
            out += "]}";
        }
        out += "],\"palette\":["; comma = false;
        if (doc) { auto palette = doc->sprite()->palette(editor ? editor->frame() : frame_t(0));
            for (int i=0; i<palette->size(); ++i) { if (comma) out += ','; comma = true; auto c=palette->getEntry(i);
                out += quote(hex(rgba_getr(c),rgba_getg(c),rgba_getb(c))); }
        }
        out += "],\"zoom\":" + std::to_string(editor ? int(editor->zoom().scale()*100) : 100) + ",\"playing\":" + (editor && editor->isPlaying() ? "true" : "false") + ",\"durations\":[";
        if (doc) for (int i=0;i<int(doc->sprite()->totalFrames());++i) { if (i) out+=','; out+=std::to_string(doc->sprite()->frameDuration(frame_t(i))); }
        out += "],\"cels\":[";
        if (doc) for (int i=0;i<int(doc->sprite()->totalFrames());++i) {
            if (i) out+=',';
            auto layer=editor ? editor->layer() : nullptr;
            out+=(layer && layer->isImage() && static_cast<doc::LayerImage*>(layer)->cel(frame_t(i))) ? "true" : "false";
        }
        out += "],\"documents\":["; comma=false;
        for(auto item:ctx->documents()) { if(comma)out+=',';comma=true; out+="{\"id\":"+std::to_string(item->id())+",\"name\":"+quote(item->name())+",\"dirty\":"+(static_cast<app::Document*>(item)->isModified()?"true":"false")+",\"active\":"+(item==doc?"true":"false")+"}"; }
        out += "],\"views\":["; comma=false;
        {
            auto workspace=App::instance()->workspace();
            auto activeWorkspaceView=workspace ? workspace->activeView() : nullptr;
            int viewIndex=0; std::map<doc::ObjectId,int> viewNumbers;
            if(workspace) for(auto workspaceView:*workspace) {
                if(dynamic_cast<HomeView*>(workspaceView)) continue;
                auto documentView=dynamic_cast<DocumentView*>(workspaceView);
                if(documentView && documentView->isPreview()) continue;
                auto viewDocument=documentView ? documentView->document() : nullptr;
                if(comma)out+=',';comma=true;
                int number=viewDocument ? ++viewNumbers[viewDocument->id()] : 1;
                auto tabView=dynamic_cast<TabView*>(workspaceView);
                std::string viewName=viewDocument ? viewDocument->name() : (tabView ? tabView->getTabText() : "工作区视图");
                bool dirty=viewDocument && viewDocument->isModified();
                out+="{\"index\":"+std::to_string(viewIndex)+",\"documentId\":"+std::to_string(viewDocument?viewDocument->id():0)+",\"number\":"+std::to_string(number)+",\"name\":"+quote(viewName)+",\"kind\":"+quote(viewDocument?"document":"workspace")+",\"dirty\":"+(dirty?"true":"false")+",\"active\":"+(workspaceView==activeWorkspaceView?"true":"false")+"}";
                ++viewIndex;
            }
        }
        out += "],\"undoHistory\":["; comma=false;
        if(doc) {
            auto history=doc->undoHistory(); const undo::UndoState* current=history->currentState();
            out+="{\"index\":0,\"label\":"; out+=quote("Initial State"); out+=",\"current\":"; out+=(current?"false":"true"); out+="}"; comma=true;
            int stateIndex=1; for(auto state=history->firstState();state;state=state->next(),++stateIndex) {
                out+=','; auto command=static_cast<app::Cmd*>(state->cmd());
                out+="{\"index\":"+std::to_string(stateIndex)+",\"label\":"+quote(command?command->label():std::string("Operation"))+",\"current\":"+(state==current?"true":"false")+"}";

            }
        }
        out += "],\"celMatrix\":["; comma=false;
        if(doc) for(auto layer:doc->sprite()->layers()) { if(comma)out+=',';comma=true;out+='['; for(int f=0;f<int(doc->sprite()->totalFrames());++f) { if(f)out+=',';auto cel=layer->isImage()?static_cast<doc::LayerImage*>(layer)->cel(frame_t(f)):nullptr;out+=cel?(cel->link()?"2":"1"):"0"; } out+=']'; }
        out += "],\"paletteAlpha\":[";
        if(doc) { auto pal=doc->sprite()->palette(editor?editor->frame():frame_t(0)); for(int i=0;i<pal->size();++i){ if(i)out+=',';out+=std::to_string(rgba_geta(pal->getEntry(i))); } }
        out += "],\"tags\":["; comma=false;
        if(doc) { int tagIndex=0; for(auto tag:doc->sprite()->frameTags()) { if(comma)out+=',';comma=true;out+="{\"index\":"+std::to_string(tagIndex++)+",\"name\":"+quote(tag->name())+",\"from\":"+std::to_string(int(tag->fromFrame())+1)+",\"to\":"+std::to_string(int(tag->toFrame())+1)+",\"color\":"+quote(hex(doc::rgba_getr(tag->color()),doc::rgba_getg(tag->color()),doc::rgba_getb(tag->color())))+",\"direction\":"+std::to_string(int(tag->aniDir()))+"}"; } }
        out += "],\"backgroundColor\":"+quote(hex(ColorBar::instance()->getBgColor().getRed(),ColorBar::instance()->getBgColor().getGreen(),ColorBar::instance()->getBgColor().getBlue()));
        out+=",\"paletteEntrySize\":"+std::to_string(ColorBar::instance()->getPaletteView()->getBoxSize())+",\"canRemap\":"+(ColorBar::instance()->yeGuoCanRemap()?"true":"false");
        out+=",\"shade\":"+quote(shade_to_string(App::instance()->contextBar()->getShade()));
        int paletteStart=0,paletteEnd=0;bool palettePicked=ColorBar::instance()->getPaletteView()->getSelectedRange(paletteStart,paletteEnd);
        out+=",\"paletteRange\":["+(palettePicked?std::to_string(paletteStart)+","+std::to_string(paletteEnd):"")+"]";
        auto paletteView=ColorBar::instance()->getPaletteView();
        auto activePalette=doc ? doc->sprite()->palette(editor ? editor->frame() : frame_t(0)) : nullptr;
        doc::PalettePicks selectedPaletteEntries;
        paletteView->getSelectedEntries(selectedPaletteEntries);
        if(activePalette && selectedPaletteEntries.size()!=activePalette->size()) selectedPaletteEntries.resize(activePalette->size());
        int selectedPaletteEntry=paletteView->getSelectedEntry();
        if(selectedPaletteEntries.picks()==0 && selectedPaletteEntry>=0 && selectedPaletteEntry<selectedPaletteEntries.size())
            selectedPaletteEntries[selectedPaletteEntry]=true;
        out+=",\"paletteSelectedEntry\":"+std::to_string(selectedPaletteEntry)+",\"paletteSelection\":[";
        bool selectedPaletteComma=false;
        for(int i=0;i<selectedPaletteEntries.size();++i) if(selectedPaletteEntries[i]) {
            if(selectedPaletteComma) out+=',';
            selectedPaletteComma=true;
            out+=std::to_string(i);
        }
        out+="]";
        const auto userPaletteDir=std::filesystem::path(get_preset_palette_filename("", ".ase")).parent_path();
        out+=",\"userPaletteDir\":"+quote(userPaletteDir.string());
        out+=",\"brushSlots\":["; comma=false;
        for(int i=1;i<=int(App::instance()->brushes().getBrushSlots().size());++i)if(App::instance()->brushes().hasBrushSlot(i)){if(comma)out+=',';comma=true;out+=std::to_string(i);}
        auto range=App::instance()->mainWindow()->getTimeline()->range();out+="],\"range\":[";
        if(range.enabled())out+=std::to_string(int(range.layerBegin()))+","+std::to_string(int(range.frameBegin())+1)+","+std::to_string(int(range.layerEnd()))+","+std::to_string(int(range.frameEnd())+1);
        out+="],\"rangeType\":"+std::to_string(int(range.type()));
        if(doc) { auto sprite=doc->sprite(); out+=",\"sprite\":{\"width\":"+std::to_string(sprite->width())+",\"height\":"+std::to_string(sprite->height())+",\"pixelFormat\":"+std::to_string(int(sprite->pixelFormat()))+",\"frames\":"+std::to_string(int(sprite->totalFrames()))+",\"paletteSize\":"+std::to_string(sprite->palette(0)->size())+",\"transparentColor\":"+std::to_string(int(sprite->transparentColor()))+"}"; }
        else out+=",\"sprite\":null";
        out += ",\"documentId\":"+std::to_string(doc ? doc->id() : 0)+",\"editGeneration\":"+std::to_string(doc ? editGeneration(doc) : 0);
        out += ",\"project\":" + quote(doc ? doc->filename() : "") + ",\"sessionProject\":" + (doc && doc->filename()==pinnedProject ? "true" : "false") + ",\"frame\":" + std::to_string(editor ? int(editor->frame())+1 : 0) + ",\"frames\":" + std::to_string(doc ? int(doc->sprite()->totalFrames()) : 0) + "}";
        if (out != lastInterface) { atomic(root / "interface.json",out); lastInterface = out; }
    }
    static std::vector<std::string> lines(const std::filesystem::path& path) {
        std::ifstream in(path, std::ios::binary);
        std::vector<std::string> result;
        std::string line;
        while (std::getline(in, line)) {
            if (!line.empty() && line.back() == '\r') line.pop_back();
            result.push_back(line);
        }
        return result;
    }
    static void atomic(const std::filesystem::path& path, const std::string& text) {
        auto temp = path; temp += ".tmp";
        { std::ofstream out(temp, std::ios::binary | std::ios::trunc); out << text; if (!out) throw std::runtime_error("Cannot write bridge state"); }
        std::error_code ec;
        for (int attempt=0;attempt<8;++attempt) {
            std::filesystem::remove(path,ec);
            ec.clear(); std::filesystem::rename(temp,path,ec);
            if (!ec) return;
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        throw std::runtime_error("Bridge state is busy; retry the operation");
    }
    void command(UIContext* ctx, const char* id) {
        auto cmd = CommandsModule::instance()->getCommandByName(id);
        if (!cmd || !cmd->isEnabled(ctx)) throw std::runtime_error("Command unavailable");
        ctx->executeCommand(cmd);
    }
    void view(UIContext* ctx, const std::string& value) {
        auto editor = ctx->activeEditor();
        if (!editor) return;
        if (value == "large") { editor->setEditorZoom(render::Zoom(3,1)); editor->centerInSpritePoint(gfx::Point(69,123)); }
        else if (value == "front") { editor->setEditorZoom(render::Zoom(6,1)); editor->centerInSpritePoint(gfx::Point(201,116)); }
        else if (value == "back") { editor->setEditorZoom(render::Zoom(6,1)); editor->centerInSpritePoint(gfx::Point(201,202)); }
        else { editor->setEditorZoom(render::Zoom(1,1)); editor->centerInSpritePoint(gfx::Point(120,125)); }
    }
    void snapshot(Document* doc, frame_t frame) {
        DocumentReader read(doc, 0);
        auto sprite = doc->sprite();
        const int width = sprite->width(), height = sprite->height();
        if (sprite->pixelFormat() != IMAGE_RGB || width <= 0 || height <= 0 ||
            width > 2048 || height > 2048 || int64_t(width) * height > 4194304)
            throw std::runtime_error("Unsupported RGBA snapshot dimensions");
        uint64_t next = revision + 1;
        auto folder = root / ("snapshot-" + std::to_string(next));
        std::filesystem::create_directories(folder);
        for (size_t i = 0; i < names.size(); ++i) {
            Layer* found = nullptr;
            for (auto layer : sprite->layers()) if (i < paintLayerIds.size() ? layer->id() == paintLayerIds[i] : layer->name() == names[i]) { found = layer; break; }
            if (!found) throw std::runtime_error("Missing paint layer: " + names[i]);
            std::unique_ptr<Image> image(Image::create(IMAGE_RGB, width, height));
            image->clear(0);
            render::Render renderer;
            renderer.setBgType(render::BgType::TRANSPARENT);
            if (found->isVisible()) renderer.renderLayer(image.get(), found, frame);
            std::ofstream output(folder / (std::to_string(i) + ".bgra"), std::ios::binary);
            // Convert each row in memory, then write it as a block.
            std::vector<unsigned char> row(size_t(width) * 4);
            for (int y = 0; y < height; ++y) {
                for (int x = 0; x < width; ++x) {
                    auto pixel = image->getPixel(x,y);
                    const size_t i = size_t(x) * 4;
                    row[i] = rgba_getb(pixel); row[i+1] = rgba_getg(pixel);
                    row[i+2] = rgba_getr(pixel); row[i+3] = rgba_geta(pixel);
                }
                output.write(reinterpret_cast<const char*>(row.data()), static_cast<std::streamsize>(row.size()));
            }
            if (!output) throw std::runtime_error("Cannot write snapshot pixels");
        }
        std::ofstream(folder / "frame.txt") << int(frame);
        std::ofstream(folder / "document.txt") << doc->id();
        revision = next; // publish only after all layers are complete
    }
    // Live canvas preview for the YeGuo inspector. Playback is independent of the
    // main editor frame, matching LibreSprite's PreviewEditorWindow behavior.
    void updatePreview(UIContext* ctx) {
        auto doc = ctx->activeDocument();
        auto editor = ctx->activeEditor();
        if (!doc || !editor) {
            previewLastDocument = nullptr;
            previewLastState = nullptr;
            previewLastFrame = frame_t(-1);
            previewFrame = frame_t(-1);
            previewPlaying = false;
            previewLastPlaying = false;
            std::error_code ignored;
            std::filesystem::remove(root / "live-preview.bgra", ignored);
            return;
        }
        auto sprite = doc->sprite();
        if (previewLastDocument != doc) {
            previewLastDocument = nullptr;
            previewLastState = nullptr;
            previewLastFrame = frame_t(-1);
            previewFrame = editor->frame();
            previewPlaying = false;
        }
        const int width = sprite->width(), height = sprite->height();
        if (width <= 0 || height <= 0 || width > 2048 || height > 2048 ||
            int64_t(width) * height > 4194304) {
            std::error_code ignored;
            std::filesystem::remove(root / "live-preview.bgra", ignored);
            previewLastDocument = nullptr;
            previewLastState = nullptr;
            previewLastFrame = frame_t(-1);
            previewLastPlaying = false;
            return;
        }
        const auto undoState = doc->undoHistory()->currentState();
        const auto now = std::chrono::steady_clock::now();
        frame_t frame = editor->frame();
        if (previewPlaying && sprite->totalFrames() > 1) {
            if (previewFrame < 0 || previewFrame >= sprite->totalFrames())
                previewFrame = editor->frame();
            if (now >= previewNextFrameAt) {
                previewFrame = frame_t((int(previewFrame) + 1) % int(sprite->totalFrames()));
                previewNextFrameAt = now + std::chrono::milliseconds(
                    std::max(1, sprite->frameDuration(previewFrame)));
            }
            frame = previewFrame;
        }
        else {
            previewPlaying = false;
            previewFrame = editor->frame();
            frame = editor->frame();
        }
        if (previewLastDocument == doc && previewLastState == undoState &&
            previewLastFrame == frame && previewLastPlaying == previewPlaying) return;
        DocumentReader guard(doc, 0);
        std::unique_ptr<Image> image(Image::create(IMAGE_RGB, width, height));
        image->clear(0);
        render::Render renderer;
        renderer.setBgType(render::BgType::TRANSPARENT);
        renderer.renderSprite(image.get(), sprite, frame);
        std::string contents = "YGPV1 " + std::to_string(width) + " " +
            std::to_string(height) + " " + std::to_string(doc->id()) + " " +
            std::to_string(int(frame)) + " " + (previewPlaying ? "1 " : "0 ") +
            std::to_string(int(sprite->totalFrames())) + "\n";
        contents.reserve(contents.size() + size_t(width) * height * 4);
        for (int y=0; y<height; ++y) for (int x=0; x<width; ++x) {
            const auto pixel = image->getPixel(x, y);
            contents.push_back(char(rgba_getb(pixel)));
            contents.push_back(char(rgba_getg(pixel)));
            contents.push_back(char(rgba_getr(pixel)));
            contents.push_back(char(rgba_geta(pixel)));
        }
        atomic(root / "live-preview.bgra", contents);
        previewLastDocument = doc;
        previewLastState = undoState;
        previewLastFrame = frame;
        previewLastPlaying = previewPlaying;
    }
    // Exit acknowledgement needs only document identities, paths and edit stamps.
    // Do not build menus, palette, cel matrices or preview pixels while saving.
    void exitState(UIContext* ctx) {
        auto active = ctx->activeDocument();
        std::string out = "{\"documentId\":" + std::to_string(active ? active->id() : 0) +
            ",\"editGeneration\":" + std::to_string(active ? editGeneration(active) : 0) +
            ",\"project\":" + quote(active ? active->filename() : "") + ",\"documents\":[";
        bool comma = false;
        for (auto item : ctx->documents()) {
            auto document = static_cast<Document*>(item);
            if (comma) out += ',';
            comma = true;
            out += "{\"id\":" + std::to_string(document->id()) +
                ",\"dirty\":" + (document->isModified() ? "true" : "false") +
                ",\"generation\":" + std::to_string(editGeneration(document)) + "}";
        }
        out += "],\"views\":[";
        comma = false;
        if (auto workspace = App::instance()->workspace()) {
            for (auto view : *workspace) {
                auto documentView = dynamic_cast<DocumentView*>(view);
                if (!documentView || documentView->isPreview() || !documentView->document()) continue;
                if (comma) out += ',';
                comma = true;
                out += "{\"documentId\":" + std::to_string(documentView->document()->id()) + "}";
            }
        }
        atomic(root / "exit-state.json", out + "]}");
    }
    void state(UIContext* ctx) {
        auto doc = ctx->activeDocument();
        std::string layer = ctx->activeEditor() && ctx->activeEditor()->layer() ? ctx->activeEditor()->layer()->name() : "";
        atomic(root / "state.txt", "YEGUO-BRIDGE-1\n" + std::to_string(revision) + "\n" +
            (doc && doc->isModified() ? "1\n" : "0\n") + reply + "\n" + error + "\n" + layer + "\n");
    }
public:
    explicit YeGuoBridge(const std::string& directory) : ui::Timer(50), root(std::filesystem::u8path(directory)) {
        auto config = lines(root / "layers.txt");
        if (config.empty()) throw std::runtime_error("Missing session configuration");
        pinnedProject = config[0];
        for (size_t i=1; i<config.size(); ++i) if (!config[i].empty()) names.push_back(config[i]);
        start();
    }
    void onTick() override {
        if (busy) return;
        busy = true;
        auto ctx = UIContext::instance();
        bool slowRefresh = (++fastTickCount >= 5);
        if (slowRefresh) fastTickCount = 0;
        try {
            auto doc = ctx->activeDocument();
            if (doc && sessionDocumentId != 0 && doc->id()==sessionDocumentId && doc->filename()!=pinnedProject) pinnedProject=doc->filename();
            if (embedded) {
                App::instance()->mainWindow()->setMode(MainWindow::EditorOnlyMode);
                App::instance()->mainWindow()->setMenuBarVisibility(false);
                App::instance()->mainWindow()->setTimelineVisibility(false);
            }
            if (!closingWorkspace && (slowRefresh || first)) interfaceState(ctx);
            if (first && doc) {
                App::instance()->mainWindow()->setMode(MainWindow::EditorOnlyMode);
                App::instance()->mainWindow()->setTimelineVisibility(false);
                for (auto layer : doc->sprite()->layers()) if (!names.empty() && layer->name() == names[0]) { ctx->activeEditor()->setLayer(layer); break; }
                std::vector<doc::ObjectId> initialIds;
                for (const auto& name : names) {
                    bool found = false;
                    for (auto layer : doc->sprite()->layers()) if (layer->name()==name) { initialIds.push_back(layer->id()); found = true; break; }
                    if (!found) throw std::runtime_error("Missing paint layer: " + name);
                }
                paintLayerIds=initialIds; sessionDocumentId=doc->id();
                view(ctx,"large"); first = false;
            }
            auto request = lines(root / "request.txt");
            bool force = false, handledRequest = false;
            if (request.size() >= 2 && request[0] != lastRequest) {
                handledRequest = true;
                lastRequest = request[0]; error.clear();
                std::string arg = request.size() > 2 ? request[2] : "";
                const auto& action = request[1];
                if (action == "exit-prepare" || action == "exit-select") {
                    closingWorkspace = true;
                    if (action == "exit-select") {
                        auto target = ctx->documents().getById(doc::ObjectId(std::stoul(arg)));
                        if (!target) throw std::runtime_error("Document no longer exists");
                        if (ctx->activeDocument() != target) {
                            auto view = ctx->getFirstDocumentView(target);
                            if (!view) throw std::runtime_error("Document view unavailable");
                            ctx->setActiveView(view);
                        }
                    }
                    if (auto editor = ctx->activeEditor()) {
                        if (editor->isPlaying()) editor->stop();
                        if (editor->isMovingPixels()) editor->dropMovingPixels();
                    }
                }
                else if (action == "exit-cancel") {
                    closingWorkspace = false;
                    force = true;
                }
                else if (action == "exit-close-saved") {
                    if (!closingWorkspace) throw std::runtime_error("Workspace exit not prepared");
                    std::map<doc::ObjectId, uint64_t> expected;
                    std::istringstream input(arg);
                    unsigned long id; uint64_t generation;
                    while (input >> id) {
                        if (!(input >> generation) || !id || !expected.emplace(doc::ObjectId(id), generation).second)
                            throw std::runtime_error("Invalid workspace close request");
                    }
                    if (!input.eof() || expected.size() != ctx->documents().size())
                        throw std::runtime_error("Workspace changed; close cancelled");
                    if (ctx->activeEditor() && ctx->activeEditor()->isMovingPixels())
                        throw std::runtime_error("Finish the selection transform before closing");
                    std::vector<doc::ObjectId> targets;
                    auto active = ctx->activeDocument();
                    auto validate = [&](Document* document) {
                        if (!document || !expected.count(document->id()) || document->isModified() ||
                            editGeneration(document) != expected.at(document->id()))
                            throw std::runtime_error("Document changed; close was cancelled");
                    };
                    // Validate every saved document before destroying any. Close inactive
                    // documents first to avoid rebuilding the active native editor for each tab.
                    for (auto item : ctx->documents()) {
                        auto document = static_cast<Document*>(item);
                        validate(document);
                        if (document != active) targets.push_back(document->id());
                    }
                    if (active) targets.push_back(active->id());
                    for (auto target : targets) {
                        auto document = static_cast<Document*>(ctx->documents().getById(target));
                        validate(document);
                        DocumentDestroyer destroyer(ctx, document, 500);
                        destroyer.destroyDocument();
                        editStamps.erase(target);
                    }
                    sessionDocumentId=0; pinnedProject.clear(); paintLayerIds.clear(); names.clear();
                    lastDocument=nullptr; lastState=nullptr; live=false;
                }
                else if (action == "save") {
                    command(ctx, CommandId::SaveFile);
                    doc = ctx->activeDocument();
                    if (doc && doc->isModified()) throw std::runtime_error("Save did not finish");
                }
                else if (action == "undo") command(ctx,CommandId::Undo);
                else if (action == "redo") command(ctx,CommandId::Redo);
                else if (action == "tool") {
                    auto tool = App::instance()->toolBox()->getToolById(arg);
                    if (!tool) throw std::runtime_error("Unknown tool");
                    App::instance()->activeToolManager()->setSelectedTool(tool);
                }
                else if (action == "color") {
                    if (arg.size() != 7 || arg[0] != '#') throw std::runtime_error("Invalid color");
                    unsigned long rgb = std::stoul(arg.substr(1), nullptr, 16);
                    App::instance()->preferences().colorBar.fgColor(Color::fromRgb((rgb>>16)&255,(rgb>>8)&255,rgb&255));
                }
                else if (action == "layer-index" || action == "layer-visible" || action == "layer-lock") {
                    if (!doc) throw std::runtime_error("No active document");
                    int index = std::stoi(arg), current = 0; bool found = false;
                    for (auto layer : doc->sprite()->layers()) if (current++ == index) { ctx->activeEditor()->setLayer(layer); found = true; break; }
                    if (!found) throw std::runtime_error("Layer no longer exists");
                    if (action == "layer-visible") { ctx->updateFlags(); command(ctx,"LayerVisibility"); force = true; }
                    if (action == "layer-lock") {
                        auto layer=ctx->activeEditor()->layer();
                        layer->setEditable(!layer->isEditable());
                    }
                }
                else if (action == "menu") {
                    int token = std::stoi(arg);
                    if (token < 0 || size_t(token) >= menuCommands.size()) throw std::runtime_error("Menu changed; reopen the menu");
                    auto entry = menuCommands[token]; auto cmd = CommandsModule::instance()->getCommandByName(entry.id.c_str());
                    cmd->loadParams(entry.params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Command unavailable");
                    bool session = doc && doc->filename()==pinnedProject;
                    ctx->executeCommand(cmd,entry.params); force = true;
                    if (session && entry.id == "SaveFileAs" && ctx->activeDocument() == doc) pinnedProject = doc->filename();
                }
                else if (action == "brush-size" || action == "opacity") {
                    auto tool = App::instance()->activeToolManager()->selectedTool();
                    auto& pref = App::instance()->preferences().tool(tool);
                    int value = std::stoi(arg);
                    if (action == "brush-size") pref.brush.size(std::clamp(value,1,256));
                    else pref.opacity(std::clamp(value,0,255));
                }
                else if (action == "pixel-perfect" || action == "tolerance" || action == "contiguous") {
                    auto tool=App::instance()->activeToolManager()->selectedTool();
                    auto& pref=App::instance()->preferences().tool(tool);
                    if (action=="pixel-perfect") pref.freehandAlgorithm(arg=="1" ? tools::FreehandAlgorithm::PIXEL_PERFECT : tools::FreehandAlgorithm::DEFAULT);
                    else if (action=="tolerance") pref.tolerance(std::clamp(std::stoi(arg),0,255));
                    else pref.contiguous(arg=="1");
                }
                else if (action == "transform-commit") {
                    auto editor=ctx->activeEditor();
                    if (editor && editor->isMovingPixels()) editor->dropMovingPixels();
                    force=true;
                }
                else if (action == "rotation-algorithm") {
                    if (arg!="0" && arg!="1") throw std::runtime_error("Unknown selection transform algorithm");
                    App::instance()->preferences().selection.rotationAlgorithm(arg=="1" ? tools::RotationAlgorithm::ROTSPRITE : tools::RotationAlgorithm::FAST);
                }
                else if (action == "grid-settings") {
                    if (!ctx->activeDocument()) throw std::runtime_error("Open a document first");
                    std::istringstream input(arg); int x=0,y=0,w=0,h=0; std::string extra;
                    if (!(input>>x>>y>>w>>h) || (input>>extra) || x < -65535 || x > 65535 || y < -65535 || y > 65535 || w < 1 || w > 65535 || h < 1 || h > 65535)
                        throw std::runtime_error("Grid bounds must use valid integer coordinates and dimensions");
                    auto& pref=App::instance()->preferences().document(ctx->activeDocument());
                    pref.grid.bounds(gfx::Rect(x,y,w,h));
                    pref.show.grid(true);
                    force=true;
                }
                else if (action == "pixel-grid" || action == "onion-skin") {
                    auto& pref=App::instance()->preferences().document(ctx->activeDocument());
                    if (action=="pixel-grid") pref.show.pixelGrid(arg=="1");
                    else pref.onionskin.active(arg=="1");
                    if (ctx->activeEditor()) ctx->activeEditor()->invalidate();
                }
                else if (action == "sprite-transparent") {
                    ContextWriter writer(ctx); auto sprite=writer.sprite();
                    if (!sprite || sprite->pixelFormat()!=IMAGE_INDEXED) throw std::runtime_error("Transparent color is only available for indexed sprites");
                    int index=std::stoi(arg); auto palette=sprite->palette(0);
                    if(index<0 || index>=palette->size()) throw std::runtime_error("Transparent color index outside palette");
                    if(color_t(index)!=sprite->transparentColor()) {
                        Transaction transaction(ctx,"Set Transparent Color");
                        DocumentApi api=writer.document()->getApi(transaction);
                        api.setSpriteTransparentColor(sprite,index); transaction.commit();
                        update_screen_for_document(writer.document()); force=true;
                    }
                }
                else if (action == "undo-state") {
                    auto document=static_cast<app::Document*>(ctx->activeDocument());
                    if(!document) throw std::runtime_error("No active document");
                    int index=std::stoi(arg); if(index<0) throw std::runtime_error("Invalid history state");
                    const undo::UndoState* target=nullptr; int current=1;
                    for(auto state=document->undoHistory()->firstState();state;state=state->next(),++current) {
                        if(current==index){target=state;break;}
                    }
                    if(index>0 && !target) throw std::runtime_error("History state no longer exists");
                    DocumentWriter writer(document,100);
                    document->undoHistory()->moveToState(target);
                    document->generateMaskBoundaries();
                    auto editor=ctx->activeEditor();
                    set_current_palette(document->sprite()->palette(editor?editor->frame():frame_t(0)),false);
                    document->notifyGeneralUpdate(); force=true;
                }
                else if (action == "tag-create") {
                    ContextWriter writer(ctx); auto sprite=writer.sprite();
                    if (!sprite) throw std::runtime_error("No active document");
                    std::istringstream input(arg); int from=0,to=0,direction=0; std::string value;
                    if(!(input>>from>>to>>direction>>value)) throw std::runtime_error("Invalid tag");
                    --from;--to;
                    if(from<0 || to<from || to>=int(sprite->totalFrames())) throw std::runtime_error("Tag range outside document");
                    if(direction<0 || direction>2) throw std::runtime_error("Invalid tag direction");
                    if(!value.empty() && value.front()=='#') value.erase(value.begin());
                    if(value.size()!=6) throw std::runtime_error("Invalid tag color");
                    unsigned long rgb=std::stoul(value,nullptr,16);
                    std::string name; std::getline(input,name); if(!name.empty() && name.front()==' ') name.erase(name.begin());
                    if(name.empty()) name="Tag";
                    auto tag=std::make_unique<doc::FrameTag>(frame_t(from),frame_t(to));
                    tag->setName(name); tag->setAniDir(static_cast<doc::AniDir>(direction));
                    tag->setColor(doc::rgba((rgb>>16)&255,(rgb>>8)&255,rgb&255,255));
                    Transaction transaction(ctx,"New Frames Tag");
                    transaction.execute(new cmd::AddFrameTag(sprite,tag.release())); transaction.commit();
                    App::instance()->timeline()->invalidate(); force=true;
                }
                else if (action == "tag-name" || action == "tag-range" || action == "tag-color" || action == "tag-direction") {
                    ContextWriter writer(ctx); auto sprite=writer.sprite();
                    if (!sprite) throw std::runtime_error("No active document");
                    std::istringstream input(arg); int index=-1;
                    if (!(input>>index) || index<0 || index>=int(sprite->frameTags().size())) throw std::runtime_error("Tag no longer exists");
                    doc::FrameTag* tag=nullptr; int current=0; for(auto item:sprite->frameTags()) { if(current++==index){tag=item;break;} }
                    if (!tag) throw std::runtime_error("Tag no longer exists");
                    Transaction transaction(ctx,"Change Frame Tag Properties");
                    if (action=="tag-name") {
                        std::string name; std::getline(input,name); if(!name.empty() && name.front()==' ') name.erase(name.begin());
                        transaction.execute(new cmd::SetFrameTagName(tag,name));
                    }
                    else if (action=="tag-range") {
                        int from=0,to=0; if(!(input>>from>>to)) throw std::runtime_error("Invalid tag range"); --from;--to;
                        if(from<0 || to<from || to>=int(sprite->totalFrames())) throw std::runtime_error("Tag range outside document");
                        transaction.execute(new cmd::SetFrameTagRange(tag,frame_t(from),frame_t(to)));
                    }
                    else if (action=="tag-direction") {
                        int direction=0; if(!(input>>direction) || direction<0 || direction>2) throw std::runtime_error("Invalid tag direction");
                        transaction.execute(new cmd::SetFrameTagAniDir(tag,static_cast<doc::AniDir>(direction)));
                    }
                    else {
                        std::string value; if(!(input>>value)) throw std::runtime_error("Invalid tag color");
                        if(!value.empty() && value.front()=='#') value.erase(value.begin());
                        if(value.size()!=6) throw std::runtime_error("Invalid tag color");
                        unsigned long rgb=std::stoul(value,nullptr,16);
                        transaction.execute(new cmd::SetFrameTagColor(tag,doc::rgba((rgb>>16)&255,(rgb>>8)&255,rgb&255,255)));
                    }
                    transaction.commit(); force=true;
                }
                else if (action == "cel-properties") {
                    std::istringstream input(arg);
                    int opacity=255, updateUserData=0;
                    unsigned long long rawColor=0;
                    std::string textHex;
                    if(!(input>>opacity>>updateUserData>>rawColor>>textHex) ||
                       updateUserData<0 || updateUserData>1 || rawColor>0xffffffffULL)
                        throw std::runtime_error("Invalid user data");
                    std::string text=textHex=="-" ? std::string() : decodeHex(textHex,"Invalid user data text");
                    doc::UserData userData;
                    userData.setColor(static_cast<doc::color_t>(rawColor));
                    userData.setText(text);
                    ContextWriter writer(ctx);
                    auto sprite=writer.sprite();
                    if(!sprite) throw std::runtime_error("No active document");
                    auto activeCel=writer.cel();
                    auto range=App::instance()->timeline()->range();
                    int count=0;
                    if(activeCel && (!range.enabled() || (range.frames()==1 && range.layers()==1)))
                        count=1;
                    else if(range.enabled()) {
                        for(auto selectedCel:sprite->uniqueCels(range.frameBegin(),range.frameEnd()))
                            if(range.inRange(sprite->layerToIndex(selectedCel->layer()))) ++count;
                    }
                    opacity=std::clamp(opacity,0,255);
                    bool changed=activeCel && (opacity!=activeCel->opacity() ||
                        (updateUserData && userData!=activeCel->data()->userData()));
                    if(count>1 || (count==1 && activeCel && changed)) {
                        Transaction transaction(ctx,"设置画格属性");
                        if(count==1 && activeCel) {
                            if(!activeCel->layer()->isBackground() && opacity!=activeCel->opacity())
                                transaction.execute(new cmd::SetCelOpacity(writer.cel(),opacity));
                            if(updateUserData && userData!=activeCel->data()->userData())
                                transaction.execute(new cmd::SetUserData(writer.cel()->data(),userData));
                        }
                        else if(range.enabled()) {
                            for(auto selectedCel:sprite->uniqueCels(range.frameBegin(),range.frameEnd())) {
                                if(!range.inRange(sprite->layerToIndex(selectedCel->layer()))) continue;
                                if(!selectedCel->layer()->isBackground() && opacity!=selectedCel->opacity())
                                    transaction.execute(new cmd::SetCelOpacity(selectedCel,opacity));
                                if(updateUserData && userData!=selectedCel->data()->userData())
                                    transaction.execute(new cmd::SetUserData(selectedCel->data(),userData));
                            }
                        }
                        transaction.commit();
                        force=true;
                    }
                }
                else if (action == "layer-user-data" || action == "cel-user-data") {
                    std::istringstream input(arg); unsigned long long rawColor=0; std::string textHex;
                    if(!(input>>rawColor>>textHex) || rawColor>0xffffffffULL) throw std::runtime_error("Invalid user data");
                    std::string text;
                    if(textHex!="-") {
                        if(textHex.size()%2) throw std::runtime_error("Invalid user data text");
                        auto hexValue=[](char c)->int { if(c>='0'&&c<='9')return c-'0'; if(c>='A'&&c<='F')return c-'A'+10; if(c>='a'&&c<='f')return c-'a'+10; return -1; };
                        text.reserve(textHex.size()/2);
                        for(size_t i=0;i<textHex.size();i+=2) { int hi=hexValue(textHex[i]),lo=hexValue(textHex[i+1]); if(hi<0||lo<0) throw std::runtime_error("Invalid user data text"); text.push_back(char((hi<<4)|lo)); }
                    }
                    doc::UserData userData; userData.setColor(static_cast<doc::color_t>(rawColor)); userData.setText(text);
                    ContextWriter writer(ctx); auto sprite=writer.sprite(); if(!sprite) throw std::runtime_error("No active document");
                    Transaction transaction(ctx,"Set User Data");
                    if(action=="layer-user-data") {
                        auto layer=writer.layer(); if(!layer) throw std::runtime_error("Select a layer first");
                        if(layer->userData()!=userData) transaction.execute(new cmd::SetUserData(layer,userData));
                    }
                    else {
                        auto range=App::instance()->timeline()->range();
                        if(range.enabled() && (range.frames()>1 || range.layers()>1)) {
                            for(auto cel:sprite->uniqueCels(range.frameBegin(),range.frameEnd()))
                                if(range.inRange(sprite->layerToIndex(cel->layer())) && cel->data()->userData()!=userData)
                                    transaction.execute(new cmd::SetUserData(cel->data(),userData));
                        }
                        else { auto cel=writer.cel(); if(!cel) throw std::runtime_error("Select a cel first"); if(cel->data()->userData()!=userData) transaction.execute(new cmd::SetUserData(cel->data(),userData)); }
                    }
                    transaction.commit(); force=true;
                }
                else if (action == "cel-opacity") {
                    ContextWriter writer(ctx); auto sprite=writer.sprite();
                    if (!sprite) throw std::runtime_error("No active document");
                    int value=std::clamp(std::stoi(arg),0,255);
                    Transaction transaction(ctx,"Set Cel Properties");
                    auto range=App::instance()->timeline()->range();
                    if (range.enabled() && (range.frames()>1 || range.layers()>1)) {
                        for (auto cel : sprite->uniqueCels(range.frameBegin(),range.frameEnd())) {
                            if (range.inRange(sprite->layerToIndex(cel->layer())) && !cel->layer()->isBackground() && cel->opacity()!=value)
                                transaction.execute(new cmd::SetCelOpacity(cel,value));
                        }
                    }
                    else {
                        auto cel=writer.cel();
                        if (!cel) throw std::runtime_error("Select a cel first");
                        if (!cel->layer()->isBackground() && cel->opacity()!=value)
                            transaction.execute(new cmd::SetCelOpacity(cel,value));
                    }
                    transaction.commit(); force=true;
                }
                else if (action == "new-layer" || action == "new-layer-set") {
                    ContextWriter writer(ctx); Sprite* sprite=writer.sprite(); Document* document=writer.document();
                    if (!sprite || !document) throw std::runtime_error("Open a document first");
                    std::string name=arg; if (name.empty()) name=(action=="new-layer" ? "Layer" : "Group");
                    Layer* activeLayer=writer.layer(); Layer* layer=nullptr;
                    Transaction transaction(ctx,action=="new-layer" ? "New Layer" : "New Layer Set");
                    DocumentApi api=document->getApi(transaction);
                    if (action=="new-layer") layer=api.newLayer(sprite,name);
                    else { layer=api.newLayerFolder(sprite); layer->setName(name); }
                    if (activeLayer && action=="new-layer") api.restackLayerAfter(layer,activeLayer);
                    transaction.commit();
                    if (ctx->activeEditor()) ctx->activeEditor()->setLayer(layer);
                    force=true;
                }
                else if (action == "layer-properties") {
                    ContextWriter writer(ctx); auto layer=writer.layer();
                    if (!layer || !layer->isImage()) throw std::runtime_error("Select an image layer first");
                    int blend=-1,opacity=-1; unsigned long long rawColor=0; std::string nameHex,textHex,extra;
                    std::istringstream input(arg);
                    if (!(input>>blend>>opacity>>rawColor>>nameHex>>textHex) || (input>>extra) ||
                        blend<0 || blend>15 || opacity<0 || opacity>255 || rawColor>0xffffffffULL)
                        throw std::runtime_error("Invalid layer properties");
                    const std::string name=nameHex=="-" ? std::string() : decodeHex(nameHex,"Invalid layer name");
                    const std::string text=textHex=="-" ? std::string() : decodeHex(textHex,"Invalid layer user data");
                    auto imageLayer=static_cast<doc::LayerImage*>(layer);
                    doc::UserData userData=layer->userData();
                    userData.setText(text); userData.setColor(static_cast<doc::color_t>(rawColor));
                    Transaction transaction(ctx,"Set Layer Properties");
                    if(name!=layer->name()) transaction.execute(new cmd::SetLayerName(layer,name));
                    if(opacity!=imageLayer->opacity()) transaction.execute(new cmd::SetLayerOpacity(imageLayer,opacity));
                    const auto mode=static_cast<doc::BlendMode>(blend);
                    if(mode!=imageLayer->blendMode()) transaction.execute(new cmd::SetLayerBlendMode(imageLayer,mode));
                    if(userData!=layer->userData()) transaction.execute(new cmd::SetUserData(layer,userData));
                    transaction.commit(); update_screen_for_document(writer.document()); force=true;
                }
                else if (action == "layer-name") {
                    ContextWriter writer(ctx); auto layer=writer.layer();
                    if (!layer) throw std::runtime_error("Select a layer first");
                    Transaction transaction(ctx,"Set Layer Name");
                    transaction.execute(new cmd::SetLayerName(layer,arg)); transaction.commit(); force=true;
                }
                else if (action == "layer-blend") {
                    ContextWriter writer(ctx); auto layer=writer.layer();
                    if (!layer || !layer->isImage()) throw std::runtime_error("Select an image layer first");
                    int value=std::clamp(std::stoi(arg),0,15);
                    Transaction transaction(ctx,"Set Layer Blend Mode");
                    transaction.execute(new cmd::SetLayerBlendMode(static_cast<doc::LayerImage*>(layer),static_cast<doc::BlendMode>(value))); transaction.commit(); force=true;
                }
                else if (action == "layer-opacity") {
                    ContextWriter writer(ctx); auto layer=writer.layer();
                    if (!layer || !layer->isImage()) throw std::runtime_error("Select an image layer first");
                    int value=std::clamp(std::stoi(arg),0,255);
                    Transaction transaction(ctx,"Set Layer Opacity");
                    transaction.execute(new cmd::SetLayerOpacity(static_cast<doc::LayerImage*>(layer),value)); transaction.commit(); force=true;
                }
                else if (action == "frame-range") {
                    Document* document=ctx->activeDocument();
                    auto editor=ctx->activeEditor();
                    if (!document || !editor || editor->isMovingPixels())
                        throw std::runtime_error("Finish the current selection transform first");
                    auto sprite=document->sprite();
                    int first=0,last=0; std::string extra;
                    std::istringstream input(arg);
                    if (!(input>>first>>last) || (input>>extra) || first<1 ||
                        last<first || last>int(sprite->totalFrames()) || sprite->countLayers()<1)
                        throw std::runtime_error("Frame selection outside document");
                    DocumentRange range;
                    range.startRange(doc::LayerIndex(0),frame_t(first-1),DocumentRange::kFrames);
                    range.endRange(doc::LayerIndex(sprite->countLayers()-1),frame_t(last-1));
                    editor->setFrame(frame_t(last-1));
                    auto timeline=App::instance()->mainWindow()->getTimeline();
                    timeline->updateUsingEditor(editor);
                    timeline->setYeGuoRange(range);
                    App::instance()->inputChain().prioritize(timeline);
                    force=true;
                }
                else if (action == "frame-range-transfer") {
                    Document* document=ctx->activeDocument();
                    auto editor=ctx->activeEditor();
                    if (!document || !editor || editor->isMovingPixels())
                        throw std::runtime_error("Finish the current selection transform first");
                    auto sprite=document->sprite();
                    int first=0,last=0,target=0,copy=0,before=0; std::string extra;
                    std::istringstream input(arg);
                    if (!(input>>first>>last>>target>>copy>>before) || (input>>extra) ||
                        first<1 || last<first || last>int(sprite->totalFrames()) ||
                        target<1 || target>int(sprite->totalFrames()) ||
                        copy<0 || copy>1 || before<0 || before>1 || sprite->countLayers()<1 ||
                        (copy && int(sprite->totalFrames())+last-first+1>4096))
                        throw std::runtime_error("Frame transfer outside document");
                    DocumentRange from,to;
                    from.startRange(doc::LayerIndex(0),frame_t(first-1),DocumentRange::kFrames);
                    from.endRange(doc::LayerIndex(sprite->countLayers()-1),frame_t(last-1));
                    to.startRange(doc::LayerIndex(0),frame_t(target-1),DocumentRange::kFrames);
                    to.endRange(doc::LayerIndex(sprite->countLayers()-1),frame_t(target-1));
                    auto place=before ? kDocumentRangeBefore : kDocumentRangeAfter;
                    DocumentRange result=copy ? copy_range(document,from,to,place)
                                              : move_range(document,from,to,place);
                    editor->setFrame(result.frameBegin());
                    auto timeline=App::instance()->mainWindow()->getTimeline();
                    timeline->updateUsingEditor(editor);
                    timeline->setYeGuoRange(result);
                    document->notifyGeneralUpdate();
                    update_screen_for_document(document);
                    App::instance()->inputChain().prioritize(timeline);
                    force=true;
                }
                else if (action == "cel-grid-transfer") {
                    // Delegate the complete cel-rectangle move/copy transaction to
                    // the original LibreSprite range engine (Timeline::dropRange).
                    // Layer indices are zero-based; frame numbers are one-based.
                    Document* document=ctx->activeDocument();
                    auto editor=ctx->activeEditor();
                    if (!document || !editor || editor->isMovingPixels())
                        throw std::runtime_error("Finish the current selection transform first");
                    auto sprite=document->sprite();
                    int l0=0,f0=0,l1=0,f1=0,dl=0,df=0,copy=0;
                    std::string extra;
                    std::istringstream input(arg);
                    if (!(input>>l0>>f0>>l1>>f1>>dl>>df>>copy) || (input>>extra) ||
                        copy<0 || copy>1 || l0<0 || l1<l0 || f0<1 || f1<f0 ||
                        l1>=sprite->countLayers() || f1>int(sprite->totalFrames()) ||
                        dl<0 || df<1 || dl+(l1-l0)>=sprite->countLayers() ||
                        df+(f1-f0)>int(sprite->totalFrames()))
                        throw std::runtime_error("Cel range outside document");
                    for (int i=l0;i<=l1;++i) {
                        auto layer=sprite->indexToLayer(doc::LayerIndex(i));
                        if (!layer || !layer->isImage() || !layer->isEditable())
                            throw std::runtime_error("Source cel layer is locked or not an image layer");
                    }
                    for (int i=dl;i<=dl+(l1-l0);++i) {
                        auto layer=sprite->indexToLayer(doc::LayerIndex(i));
                        if (!layer || !layer->isImage() || !layer->isEditable())
                            throw std::runtime_error("Target cel layer is locked or not an image layer");
                    }
                    DocumentRange from,to;
                    from.startRange(doc::LayerIndex(l0),frame_t(f0-1),DocumentRange::kCels);
                    from.endRange(doc::LayerIndex(l1),frame_t(f1-1));
                    to.startRange(doc::LayerIndex(dl),frame_t(df-1),DocumentRange::kCels);
                    to.endRange(doc::LayerIndex(dl+(l1-l0)),frame_t(df+(f1-f0)-1));
                    auto result=copy ? copy_range(document,from,to,kDocumentRangeAfter)
                                     : move_range(document,from,to,kDocumentRangeAfter);
                    auto timeline=App::instance()->mainWindow()->getTimeline();
                    editor->setLayer(sprite->indexToLayer(result.layerEnd()));
                    editor->setFrame(result.frameEnd());
                    timeline->updateUsingEditor(editor);
                    timeline->setYeGuoRange(result);
                    document->notifyGeneralUpdate();
                    update_screen_for_document(document);
                    App::instance()->inputChain().prioritize(timeline);
                    force=true;
                }
                else if (action == "cel-transfer") {
                    ContextWriter writer(ctx); auto sprite=writer.sprite(); auto layer=writer.layer(); auto editor=ctx->activeEditor(); Document* document=writer.document();
                    if(!sprite || !layer || !editor || !document) throw std::runtime_error("No active cel context");
                    if(!layer->isImage()) throw std::runtime_error("Select an image layer first");
                    int source=0,target=0,copy=0; std::string extra; std::istringstream input(arg);
                    if(!(input>>source>>target>>copy) || (input>>extra) || source<1 || target<1 || source>int(sprite->totalFrames()) || target>int(sprite->totalFrames()) || (copy!=0 && copy!=1))
                        throw std::runtime_error("Invalid cel transfer");
                    if(source==target) { force=true; }
                    else {
                        auto imageLayer=static_cast<doc::LayerImage*>(layer);
                        if(!imageLayer->cel(frame_t(source-1))) throw std::runtime_error("Source frame has no cel on the current layer");
                        Transaction transaction(ctx,copy ? "Copy Cel" : "Move Cel");
                        DocumentApi api=document->getApi(transaction);
                        if(copy) api.copyCel(imageLayer,frame_t(source-1),imageLayer,frame_t(target-1));
                        else api.moveCel(imageLayer,frame_t(source-1),imageLayer,frame_t(target-1));
                        transaction.commit();
                        editor->setFrame(frame_t(target-1));
                        update_screen_for_document(document);
                        force=true;
                    }
                }                else if (action == "frame-duration") {
                    ContextWriter writer(ctx); auto editor=ctx->activeEditor();
                    if (!editor || !writer.sprite()) throw std::runtime_error("No active frame");
                    int duration=std::clamp(std::stoi(arg),1,65535);
                    Transaction transaction(ctx,"Set Frame Duration");
                    transaction.execute(new cmd::SetFrameDuration(writer.sprite(),editor->frame(),duration)); transaction.commit();
                }
                else if (action == "frame-range-duration") {
                    ContextWriter writer(ctx);
                    if (!writer.sprite()) throw std::runtime_error("No active document");
                    int first=0,last=0,duration=0; std::istringstream input(arg);
                    if (!(input>>first>>last>>duration)) throw std::runtime_error("Invalid frame range duration");
                    first-=1; last-=1; duration=std::clamp(duration,1,65535);
                    if (first<0 || last<first || last>=int(writer.sprite()->totalFrames())) throw std::runtime_error("Frame range outside document");
                    Transaction transaction(ctx,"Frame Duration");
                    DocumentApi api=writer.document()->getApi(transaction);
                    if (first==last) api.setFrameDuration(writer.sprite(),frame_t(first),duration);
                    else api.setFrameRangeDuration(writer.sprite(),frame_t(first),frame_t(last),duration);
                    transaction.commit(); force=true;
                }
                else if (action == "zoom") {
                    auto editor=ctx->activeEditor(); if (!editor || !doc) throw std::runtime_error("No active document");
                    auto zoom=editor->zoom();
                    if (arg=="in") zoom.in();
                    else if (arg=="out") zoom.out();
                    else if (arg=="fit") {
                        auto area=ui::View::getView(editor)->viewportBounds();
                        double fit=std::min(double(area.w-16)/doc->sprite()->width(),double(area.h-16)/doc->sprite()->height());
                        zoom=render::Zoom::fromScale(std::max(.125,fit));
                        if (zoom.scale()>fit) zoom.out();
                    }
                    else zoom=render::Zoom::fromScale(std::clamp(std::stod(arg),12.5,6400.0)/100.0);
                    editor->setEditorZoom(zoom);
                    if (arg=="fit") editor->centerInSpritePoint(gfx::Point(doc->sprite()->width()/2,doc->sprite()->height()/2));
                }
                else if (action == "delete-frame") {
                    ContextWriter writer(ctx);
                    auto editor = ctx->activeEditor();
                    Document* document = writer.document();
                    Sprite* sprite = writer.sprite();
                    if (!editor || !document || !sprite) throw std::runtime_error("No active frame");
                    if (sprite->totalFrames() <= 1) throw std::runtime_error("At least one frame must remain");
                    auto* timeline = App::instance()->mainWindow()->getTimeline();
                    if (timeline) {
                        auto range = timeline->range();
                        range.disableRange();
                        timeline->setYeGuoRange(range);
                    }
                    const frame_t removedFrame = editor->frame();
                    Transaction transaction(ctx, "Remove Frame");
                    DocumentApi api = document->getApi(transaction);
                    api.removeFrame(sprite, removedFrame);
                    transaction.commit();
                    const frame_t nextFrame = std::min<frame_t>(removedFrame, sprite->lastFrame());
                    editor->setFrame(nextFrame);
                    update_screen_for_document(document);
                    force = true;
                }
                else if (action == "frame") {
                    if (!doc) throw std::runtime_error("No active document");
                    int value = std::stoi(arg)-1;
                    if (value < 0 || value >= int(doc->sprite()->totalFrames())) throw std::runtime_error("Frame no longer exists");
                    ctx->activeEditor()->setFrame(frame_t(value)); force = true;
                }
                else if (action == "setting") setSetting(ctx,arg);
                else if (action == "shade") {
                    std::istringstream input(arg); int index; Shade shade;
                    if(!doc)throw std::runtime_error("Open a document first");auto pal=doc->sprite()->palette(ctx->activeEditor()->frame());
                    while(input>>index){if(index<1 || index>pal->size())throw std::runtime_error("Shade color index outside palette");shade.push_back(Color::fromIndex(index-1));}
                    if(shade.size()<2 || shade.size()>256)throw std::runtime_error("Use 2 to 256 palette indices separated by spaces");
                    App::instance()->contextBar()->setYeGuoShade(shade);
                }
                else if (action == "brush-save") {
                    auto& brushes=App::instance()->brushes(); auto slot=brushes.addBrushSlot(App::instance()->contextBar()->createBrushSlotFromPreferences());brushes.lockBrushSlot(slot);
                }
                else if (action == "brush-load" || action == "brush-delete") {
                    int slot=std::stoi(arg);auto& brushes=App::instance()->brushes();if(!brushes.hasBrushSlot(slot))throw std::runtime_error("Brush slot no longer exists");
                    if(action=="brush-load")App::instance()->contextBar()->setActiveBrushBySlot(slot);else brushes.removeBrushSlot(slot);
                }
                else if (action == "document") {
                    auto document=ctx->documents().getById(doc::ObjectId(std::stoul(arg)));
                    if(!document) throw std::runtime_error("文档已不存在");
                    auto view=ctx->getFirstDocumentView(document); if(!view) throw std::runtime_error("文档视图不可用");
                    ctx->setActiveView(view); force=true;
                }
                else if (action == "view-select" || action == "view-close") {
                    int requested=std::stoi(arg); if(requested<0)throw std::runtime_error("文档视图不可用");
                    auto workspace=App::instance()->workspace(); if(!workspace)throw std::runtime_error("文档视图不可用");
                    WorkspaceView* target=nullptr; int index=0;
                    for(auto workspaceView:*workspace) {
                        if(dynamic_cast<HomeView*>(workspaceView))continue;
                        auto documentView=dynamic_cast<DocumentView*>(workspaceView);
                        if(documentView && documentView->isPreview())continue;
                        if(index++==requested){target=workspaceView;break;}
                    }
                    if(!target)throw std::runtime_error("工作区视图不可用");
                    if(action=="view-select") workspace->setActiveView(target);
                    else workspace->closeView(target,false);
                    force=true;
                }
                else if (action == "view-duplicate") {
                    auto workspace=App::instance()->workspace(); if(!workspace || !workspace->activeView())throw std::runtime_error("文档视图不可用");
                    workspace->duplicateActiveView(); force=true;
                }
                else if (action == "view-split") {
                    std::istringstream input(arg); int requested=-1; std::string side,extra;
                    if(!(input>>requested>>side) || (input>>extra) || requested<0 ||
                       (side!="left" && side!="right" && side!="top" && side!="bottom"))
                        throw std::runtime_error("分屏参数无效");
                    auto workspace=App::instance()->workspace(); if(!workspace)throw std::runtime_error("文档视图不可用");
                    WorkspaceView* target=nullptr; int index=0;
                    for(auto workspaceView:*workspace) {
                        if(dynamic_cast<HomeView*>(workspaceView))continue;
                        auto documentView=dynamic_cast<DocumentView*>(workspaceView);
                        if(documentView && documentView->isPreview())continue;
                        if(index++==requested){target=workspaceView;break;}
                    }
                    if(!target)throw std::runtime_error("工作区视图不可用");
                    ui::Widget* widget=target->getContentWidget();
                    while(widget && widget->type()!=WorkspacePanel::Type()) widget=widget->parent();
                    auto panel=widget ? static_cast<WorkspacePanel*>(widget) : nullptr;
                    if(!panel)throw std::runtime_error("无法定位当前视图面板");
                    gfx::Rect rc=panel->childrenBounds();
                    if(rc.w<=2 || rc.h<=2)throw std::runtime_error("当前视图空间不足，无法分屏");
                    gfx::Point point(rc.x+rc.w/2,rc.y+rc.h/2);
                    if(side=="left")point.x=rc.x+1;
                    else if(side=="right")point.x=rc.x+rc.w-1;
                    else if(side=="top")point.y=rc.y+1;
                    else point.y=rc.y+rc.h-1;
                    auto result=panel->dropViewAt(point,panel,target,true);
                    if(result==DropViewAtResult::NOTHING)throw std::runtime_error("当前视图无法在指定方向分屏");
                    force=true;
                }
                else if (action == "background-color") {
                    if(arg.size()!=7 || arg[0]!='#' || arg.find_first_not_of("0123456789abcdefABCDEF",1)!=std::string::npos) throw std::runtime_error("Use #RRGGBB");
                    auto rgb=std::stoul(arg.substr(1),nullptr,16); ColorBar::instance()->setBgColor(Color::fromRgb((rgb>>16)&255,(rgb>>8)&255,rgb&255));
                }
                else if (action == "canvas-size") {
                    if (!doc) throw std::runtime_error("No active document");
                    int left,right,top,bottom; std::string extra; std::istringstream input(arg);
                    if (!(input>>left>>right>>top>>bottom) || (input>>extra) ||
                        left < -65535 || left > 65535 || right < -65535 || right > 65535 ||
                        top < -65535 || top > 65535 || bottom < -65535 || bottom > 65535)
                        throw std::runtime_error("Invalid canvas bounds");
                    ContextReader reader(ctx); ContextWriter writer(reader); Document* document=writer.document(); Sprite* sprite=writer.sprite();
                    if (!document || !sprite) throw std::runtime_error("No active sprite");
                    long long x1=-static_cast<long long>(left), y1=-static_cast<long long>(top);
                    long long x2=static_cast<long long>(sprite->width())+right;
                    long long y2=static_cast<long long>(sprite->height())+bottom;
                    if (x2<=x1) x2=x1+1; if (y2<=y1) y2=y1+1;
                    if (x2-x1>65535 || y2-y1>65535) throw std::runtime_error("Canvas size must be 1-65535 pixels");
                    Transaction transaction(ctx,"Canvas Size");
                    DocumentApi api=document->getApi(transaction);
                    api.cropSprite(sprite,gfx::Rect(static_cast<int>(x1),static_cast<int>(y1),static_cast<int>(x2-x1),static_cast<int>(y2-y1)));
                    transaction.commit();
                    document->generateMaskBoundaries();
                    update_screen_for_document(document);
                    force=true;
                }
                else if (action == "sprite-size") {
                    if (!doc) throw std::runtime_error("No active document");
                    int width,height,method; std::string extra; std::istringstream input(arg);
                    if (!(input>>width>>height>>method) || (input>>extra) ||
                        width<1 || width>65535 || height<1 || height>65535 || method<0 || method>2)
                        throw std::runtime_error("Invalid image dimensions or resize method");
                    Params params;
                    params.set("use-ui","false");
                    const auto widthText=std::to_string(width), heightText=std::to_string(height);
                    params.set("width",widthText.c_str()); params.set("height",heightText.c_str());
                    const char* resizeMethod=method==1 ? "bilinear" : (method==2 ? "rotsprite" : "nearest-neighbor");
                    params.set("resize-method",resizeMethod);
                    auto cmd=CommandsModule::instance()->getCommandByName("SpriteSize");
                    if (!cmd) throw std::runtime_error("Sprite Size command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Sprite Size unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }
                else if (action == "commit-generated-frames") { commitGenerated(ctx,arg); force=true; }
                else if (action == "bind-template") {
                    unsigned long id=0; uint64_t expected=0; std::string job,extra; std::istringstream input(arg);
                    if(!(input>>id>>expected>>job) || (input>>extra) || job.size()!=32 || job.find_first_not_of("0123456789abcdef")!=std::string::npos)
                        throw std::runtime_error("Invalid template binding request");
                    if(!doc || doc->id()!=doc::ObjectId(id) || editGeneration(doc)!=expected)
                        throw std::runtime_error("Document changed; template binding cancelled");
                    if(ctx->activeEditor()->isMovingPixels())throw std::runtime_error("Finish the selection transform before switching template");
                    const int bindWidth = doc->sprite()->width(), bindHeight = doc->sprite()->height();
                    const bool supportedTemplateSize =
                        (bindWidth == 240 && bindHeight == 250) ||
                        (bindWidth == 320 && bindHeight == 250) ||
                        (bindWidth == 700 && bindHeight == 840);
                    if(!supportedTemplateSize || doc->sprite()->pixelFormat()!=IMAGE_RGB)
                        throw std::runtime_error("模板画布尺寸必须为 240×250、320×250 或 700×840 RGBA");
                    auto config=lines(root/("binding-"+job+".txt"));
                    if(config.size()<2 || config.size()>256 || config[0]!=doc->filename())throw std::runtime_error("Invalid template layer configuration");
                    std::vector<std::string> nextNames; std::vector<doc::ObjectId> nextIds;
                    for(size_t i=1;i<config.size();++i) {
                        if(config[i].empty() || std::find(nextNames.begin(),nextNames.end(),config[i])!=nextNames.end())throw std::runtime_error("Duplicate template layer binding");
                        Layer* found=nullptr;
                        for(auto layer:doc->sprite()->layers())if(layer->name()==config[i]) {
                            if(found)throw std::runtime_error("Ambiguous template layer name"); found=layer;
                        }
                        if(!found || !found->isImage())throw std::runtime_error("Template paint layer is missing");
                        nextNames.push_back(config[i]); nextIds.push_back(found->id());
                    }
                    pinnedProject=doc->filename(); sessionDocumentId=doc->id(); names=nextNames; paintLayerIds=nextIds;
                    auto editor=ctx->activeEditor(); auto selected=editor->layer();
                    if(!selected || std::find(nextIds.begin(),nextIds.end(),selected->id())==nextIds.end())
                        for(auto layer:doc->sprite()->layers())if(layer->id()==nextIds[0]){editor->setLayer(layer);break;}

                    lastDocument=nullptr; lastState=nullptr; live=true; force=true;
                }
                else if (action == "close-document") {
                    unsigned long id=0; uint64_t expected=0; int discard=0; std::string extra; std::istringstream input(arg);
                    if(!(input>>id>>expected>>discard) || (input>>extra) || !id || (discard!=0 && discard!=1))throw std::runtime_error("Invalid document close request");
                    auto document=static_cast<Document*>(ctx->documents().getById(doc::ObjectId(id)));
                    if(!document)throw std::runtime_error("Document no longer exists");
                    if(ctx->activeDocument()==document && ctx->activeEditor() && ctx->activeEditor()->isMovingPixels())throw std::runtime_error("Finish the selection transform before closing");
                    if(editGeneration(document)!=expected)throw std::runtime_error("Document changed; close was cancelled");
                    if(document->isModified() && !discard)throw std::runtime_error("Save or confirm discard before closing");
                    // The host already obtained save/discard consent. Never enter a native
                    // synchronous Alert from a child-window command/timer callback.
                    const bool session=document->id()==sessionDocumentId;
                    DocumentDestroyer destroyer(ctx,document,500);
                    destroyer.destroyDocument();
                    editStamps.erase(doc::ObjectId(id));
                    if(session){sessionDocumentId=0;pinnedProject.clear();paintLayerIds.clear();names.clear();live=false;}
                    lastDocument=nullptr;lastState=nullptr;force=false;
                }
                else if (action == "new-document") {
                    int width,height,format,background;std::string extra;std::istringstream input(arg);
                    if(!(input>>width>>height>>format>>background)||(input>>extra)||width<1||width>4096||height<1||height>4096||format<0||format>2||background<0||background>2)throw std::runtime_error("Invalid new document options");
                    std::unique_ptr<doc::Sprite> sprite(doc::Sprite::createBasicSprite(static_cast<doc::PixelFormat>(format),width,height,get_default_palette()->size()));
                    if(format!=IMAGE_GRAYSCALE)get_default_palette()->copyColorsTo(*sprite->palette(frame_t(0)));
                    if(background!=0) {
                        auto layer=static_cast<doc::LayerImage*>(sprite->folder()->getFirstLayer());layer->configureAsBackground();
                        auto color=background==1?Color::fromRgb(255,255,255):Color::fromRgb(0,0,0);
                        auto old=get_current_palette()->clone();set_current_palette(get_default_palette(),false);
                        doc::clear_image(layer->cel(frame_t(0))->image(),color_utils::color_for_target(color,ColorTarget(ColorTarget::BackgroundLayer,sprite->pixelFormat(),sprite->transparentColor())));
                        set_current_palette(old.get(),false);
                    }
                    std::unique_ptr<app::Document> created(new app::Document(sprite.get()));sprite.release();
                    created->setFilename("Sprite-"+std::to_string(std::chrono::system_clock::now().time_since_epoch().count()));created->setContext(ctx);created.release();force=true;
                }
                else if (action == "palette-preset") {
                    if(!doc || arg.empty() || arg.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_")!=std::string::npos)throw std::runtime_error("Invalid palette preset");
                    ResourceFinder finder; finder.includeBinDir(("data/palettes/"+arg+".gpl").c_str()); if(!finder.findFirst())throw std::runtime_error("Bundled palette not found");
                    auto palette=load_palette(finder.filename().c_str());if(!palette)throw std::runtime_error("Cannot read bundled palette");
                    auto cmd=static_cast<SetPaletteCommand*>(CommandsModule::instance()->getCommandByName(CommandId::SetPalette));cmd->setPalette(palette.get());ctx->executeCommand(cmd);force=true;
                }
                else if (action == "open-document") {
                    const std::string filename=decodeHex(arg,"Invalid document path");
                    if(filename.empty()) throw std::runtime_error("Document path is empty");
                    auto cmd=CommandsModule::instance()->getCommandByName(CommandId::OpenFile);
                    if(!cmd) throw std::runtime_error("Open File command unavailable");
                    Params params; params.set("filename",filename.c_str());
                    ctx->executeCommand(cmd,params);
                    force=true;
                }
                else if (action == "save-document-as" || action == "save-document-copy-as") {
                    const std::string filename=decodeHex(arg,"Invalid document path");
                    if(filename.empty()) throw std::runtime_error("Document path is empty");
                    const char* commandId=(action == "save-document-copy-as" ? CommandId::SaveFileCopyAs : CommandId::SaveFileAs);
                    auto cmd=CommandsModule::instance()->getCommandByName(commandId);
                    if(!cmd) throw std::runtime_error("Save As command unavailable");
                    Params params; params.set("filename",filename.c_str());
                    ctx->executeCommand(cmd,params);
                    force=true;
                }
                else if (action == "palette-load") {
                    const std::string filename=decodeHex(arg,"Invalid palette path");
                    if(filename.empty()) throw std::runtime_error("Palette path is empty");
                    auto palette=load_palette(filename.c_str());
                    if(!palette) throw std::runtime_error("Cannot read palette file");
                    auto cmd=static_cast<SetPaletteCommand*>(CommandsModule::instance()->getCommandByName(CommandId::SetPalette));
                    if(!cmd) throw std::runtime_error("Set Palette command unavailable");
                    cmd->setPalette(palette.get());
                    ctx->executeCommand(cmd);
                    force=true;
                }
                else if (action == "palette-save") {
                    const std::string filename=decodeHex(arg,"Invalid palette path");
                    if(filename.empty()) throw std::runtime_error("Palette path is empty");
                    const doc::Palette* palette=get_current_palette();
                    if(!palette) throw std::runtime_error("No current palette to save");
                    if(!save_palette(filename.c_str(),*palette,16)) throw std::runtime_error("Cannot save this palette format");
                    force=true;
                }
                else if (action == "palette-pick") {
                    if(!doc || !ctx->activeEditor())throw std::runtime_error("Open a document first");int index=std::stoi(arg);
                    auto palette=doc->sprite()->palette(ctx->activeEditor()->frame());if(index<0 || index>=palette->size())throw std::runtime_error("Color index outside palette");auto bar=ColorBar::instance(); auto view=bar->getPaletteView(); bar->setFgColor(Color::fromIndex(index)); view->deselect(); view->selectRange(index,index); App::instance()->inputChain().prioritize(bar);
                }
                else if (action == "palette-range") {
                    int first,last;std::istringstream input(arg);if(!doc || !(input>>first>>last))throw std::runtime_error("Invalid palette range");auto palette=doc->sprite()->palette(ctx->activeEditor()->frame());
                    if(std::min(first,last)<0 || std::max(first,last)>=palette->size())throw std::runtime_error("Palette range outside colors");auto view=ColorBar::instance()->getPaletteView();view->deselect();view->selectRange(first,last);App::instance()->inputChain().prioritize(ColorBar::instance());
                }
                else if (action == "duplicate-sprite") {
                    std::istringstream input(arg);
                    int flatten=0;
                    if (!(input>>flatten) || (flatten!=0 && flatten!=1))
                        throw std::runtime_error("Invalid duplicate sprite options");
                    std::string name; std::getline(input,name);
                    while (!name.empty() && name.front()==' ') name.erase(name.begin());
                    if (name.empty()) throw std::runtime_error("Duplicate name is empty");
                    Params params;
                    params.set("flatten", flatten ? "true" : "false");
                    params.set("name", name.c_str());
                    auto cmd=CommandsModule::instance()->getCommandByName("DuplicateSprite");
                    if (!cmd) throw std::runtime_error("Duplicate Sprite command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Duplicate Sprite unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "replace-color") {
                    std::istringstream input(arg);
                    std::string fromHex, toHex, extra; int tolerance=0;
                    if (!(input>>fromHex>>toHex>>tolerance) || (input>>extra) ||
                        fromHex.size()!=7 || toHex.size()!=7 || fromHex[0]!='#' || toHex[0]!='#' ||
                        tolerance<0 || tolerance>255)
                        throw std::runtime_error("Invalid replace color options");
                    auto toColorString=[](const std::string& hex){
                        unsigned rgb=std::stoul(hex.substr(1),nullptr,16);
                        const int r=(rgb>>16)&255, g=(rgb>>8)&255, b=rgb&255;
                        return std::string("rgb{")+std::to_string(r)+","+std::to_string(g)+","+std::to_string(b)+",255}";
                    };
                    const auto from=toColorString(fromHex), to=toColorString(toHex);
                    const auto toleranceText=std::to_string(tolerance);
                    Params params;
                    params.set("from",from.c_str());
                    params.set("to",to.c_str());
                    params.set("tolerance",toleranceText.c_str());
                    auto cmd=CommandsModule::instance()->getCommandByName("ReplaceColor");
                    if (!cmd) throw std::runtime_error("Replace Color command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Replace Color unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "mask-by-color") {
                    std::istringstream input(arg);
                    std::string hex; int tolerance=0; std::string extra;
                    if (!(input>>hex>>tolerance) || (input>>extra) || hex.size()!=7 || hex[0]!='#' ||
                        tolerance<0 || tolerance>255)
                        throw std::runtime_error("Invalid color selection options");
                    unsigned rgb=std::stoul(hex.substr(1),nullptr,16);
                    const int r=(rgb>>16)&255, g=(rgb>>8)&255, b=rgb&255;
                    const std::string color="rgb{"+std::to_string(r)+","+std::to_string(g)+","+std::to_string(b)+",255}";
                    const auto toleranceText=std::to_string(tolerance);
                    Params params;
                    params.set("color",color.c_str());
                    params.set("tolerance",toleranceText.c_str());
                    auto cmd=CommandsModule::instance()->getCommandByName("MaskByColor");
                    if (!cmd) throw std::runtime_error("Mask By Color command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Mask By Color unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "modify-selection") {
                    std::istringstream input(arg);
                    int modifier=0, quantity=1, brush=0; std::string extra;
                    if (!(input>>modifier>>quantity>>brush) || (input>>extra) ||
                        modifier<0 || modifier>2 || quantity<1 || quantity>100 || brush<0 || brush>1)
                        throw std::runtime_error("Invalid selection modifier");
                    Params params;
                    params.set("modifier", modifier==0 ? "border" : (modifier==1 ? "expand" : "contract"));
                    const auto quantityText=std::to_string(quantity);
                    params.set("quantity", quantityText.c_str());
                    params.set("brush", brush==0 ? "circle" : "square");
                    auto cmd=CommandsModule::instance()->getCommandByName("ModifySelection");
                    if (!cmd) throw std::runtime_error("Modify Selection command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Modify Selection unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "color-quantization") {
                    std::istringstream input(arg);
                    int mode=0,ncolors=256,alpha=1,rangeStart=1,rangeEnd=1; std::string extra;
                    if (!(input>>mode>>ncolors>>alpha>>rangeStart>>rangeEnd) || (input>>extra) ||
                        mode<0 || mode>2 || ncolors<1 || ncolors>65535 ||
                        (alpha!=0 && alpha!=1) || rangeStart<1 || rangeEnd<rangeStart)
                        throw std::runtime_error("Invalid color quantization options");
                    Params params;
                    const auto modeText=std::to_string(mode), countText=std::to_string(ncolors);
                    const auto startText=std::to_string(rangeStart), endText=std::to_string(rangeEnd);
                    params.set("mode",modeText.c_str());
                    params.set("ncolors",countText.c_str());
                    params.set("alpha",alpha ? "true" : "false");
                    params.set("range-start",startText.c_str());
                    params.set("range-end",endText.c_str());
                    auto cmd=CommandsModule::instance()->getCommandByName("ColorQuantization");
                    if (!cmd) throw std::runtime_error("Color Quantization command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Color Quantization unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "filter-despeckle") {
                    std::istringstream input(arg);
                    int width=3,height=3,tiled=0,target=1; std::string extra;
                    if (!(input>>width>>height>>tiled>>target) || (input>>extra) ||
                        width<1 || width>31 || height<1 || height>31 || tiled<0 || tiled>3 || target<0 || target>6)
                        throw std::runtime_error("Invalid Despeckle options");
                    if (!ctx->activeDocument()) throw std::runtime_error("Open a document first");
                    filters::MedianFilter filter;
                    filter.setTiledMode(static_cast<filters::TiledMode>(tiled));
                    filter.setSize(width,height);
                    FilterManagerImpl manager(ctx,&filter);
                    manager.setTarget(channelTarget(target));
                    manager.applyToTarget();
                    force=true;
                }                else if (action == "filter-convolution") {
                    std::istringstream input(arg);
                    std::string nameHex,extra; int tiled=0,target=-1;
                    if (!(input>>nameHex>>tiled>>target) || (input>>extra) || tiled<0 || tiled>3 || target< -1 || target>6)
                        throw std::runtime_error("Invalid convolution matrix options");
                    if (!ctx->activeDocument()) throw std::runtime_error("Open a document first");
                    const std::string name=decodeHex(nameHex,"Invalid convolution matrix name");
                    app::ConvolutionMatrixStock stock;
                    auto matrix=stock.getByName(name.c_str());
                    if (!matrix) throw std::runtime_error("Unknown convolution matrix: "+name);
                    filters::ConvolutionMatrixFilter filter;
                    filter.setTiledMode(static_cast<filters::TiledMode>(tiled));
                    filter.setMatrix(matrix);
                    FilterManagerImpl manager(ctx,&filter);
                    manager.setTarget(target<0 ? matrix->getDefaultTarget() : channelTarget(target));
                    manager.applyToTarget();
                    force=true;
                }                else if (action == "filter-color-curve") {
                    std::istringstream input(arg);
                    std::string pointsHex,extra; int target=1;
                    if (!(input>>pointsHex>>target) || (input>>extra) || target<0 || target>6)
                        throw std::runtime_error("Invalid color curve options");
                    if (!ctx->activeDocument()) throw std::runtime_error("Open a document first");
                    const std::string pointsText=decodeHex(pointsHex,"Invalid color curve points");
                    filters::ColorCurve curve(filters::ColorCurve::Linear);
                    std::istringstream pointStream(pointsText);
                    std::string pointToken; int previousX=-1,count=0;
                    while (std::getline(pointStream,pointToken,';')) {
                        const auto comma=pointToken.find(',');
                        if (comma==std::string::npos) throw std::runtime_error("Invalid color curve point");
                        const int x=std::stoi(pointToken.substr(0,comma));
                        const int y=std::stoi(pointToken.substr(comma+1));
                        if (x<0 || x>255 || y<0 || y>255 || x<=previousX)
                            throw std::runtime_error("Curve points must be ordered within 0..255");
                        curve.addPoint(gfx::Point(x,y));
                        previousX=x; ++count;
                    }
                    if (count<2 || curve.begin()->x!=0 || curve.end()[-1].x!=255)
                        throw std::runtime_error("Color curve must include endpoints 0 and 255");
                    filters::ColorCurveFilter filter;
                    filter.setCurve(&curve);
                    FilterManagerImpl manager(ctx,&filter);
                    manager.setTarget(channelTarget(target));
                    manager.applyToTarget();
                    force=true;
                }                else if (action == "filter-invert") {
                    std::istringstream input(arg); int target=1; std::string extra;
                    if (!(input>>target) || (input>>extra) || target<0 || target>6)
                        throw std::runtime_error("Invalid invert color options");
                    if (!ctx->activeDocument()) throw std::runtime_error("Open a document first");
                    filters::InvertColorFilter filter;
                    FilterManagerImpl manager(ctx,&filter);
                    manager.setTarget(channelTarget(target));
                    manager.applyToTarget();
                    force=true;
                }                else if (action == "shortcut-key-add" || action == "shortcut-key-remove") {
                    std::istringstream input(arg); int index=-1; std::string accelHex,extra;
                    if (!(input>>index>>accelHex) || (input>>extra) || index<0)
                        throw std::runtime_error("Invalid keyboard shortcut request");
                    Key* target=nullptr; int current=0;
                    for(auto key:*KeyboardShortcuts::instance()) { if(current++==index){target=key;break;} }
                    if(!target) throw std::runtime_error("Shortcut list changed; reopen the shortcut editor");
                    const std::string accelText=decodeHex(accelHex,"Invalid keyboard shortcut");
                    ui::Accelerator accel(accelText);
                    if(accel.isEmpty()) throw std::runtime_error("Invalid keyboard shortcut");
                    if(action=="shortcut-key-add") target->add(accel,KeySource::UserDefined);
                    else target->disableAccel(accel);
                    if(target->type()==KeyType::Command && target->command())
                        AppMenus::instance()->applyShortcutToMenuitemsWithCommand(target->command(),target->params(),target);
                    saveKeyboardShortcuts(); force=true;
                }                else if (action == "shortcut-menu-add" || action == "shortcut-menu-remove") {
                    std::istringstream input(arg); int token=-1; std::string accelHex,extra;
                    if (!(input>>token>>accelHex) || (input>>extra) || token<0 || size_t(token)>=menuCommands.size())
                        throw std::runtime_error("Invalid menu shortcut request");
                    const std::string accelText=decodeHex(accelHex,"Invalid keyboard shortcut");
                    ui::Accelerator accel(accelText);
                    if(accel.isEmpty()) throw std::runtime_error("Invalid keyboard shortcut");
                    const auto entry=menuCommands[token];
                    auto cmd=CommandsModule::instance()->getCommandByName(entry.id.c_str());
                    if(!cmd) throw std::runtime_error("Command unavailable");
                    Key* target=KeyboardShortcuts::instance()->command(entry.id.c_str(),entry.params);
                    if(!target) throw std::runtime_error("Shortcut target unavailable");
                    if(action=="shortcut-menu-add") target->add(accel,KeySource::UserDefined);
                    else target->disableAccel(accel);
                    AppMenus::instance()->applyShortcutToMenuitemsWithCommand(cmd,entry.params,target);
                    saveKeyboardShortcuts(); force=true;
                }                else if (action == "shortcut-reset") {
                    KeyboardShortcuts::instance()->reset();
                    saveKeyboardShortcuts(); force=true;
                }                else if (action == "shortcut-import" || action == "shortcut-export") {
                    const std::string filename=decodeHex(arg,"Invalid shortcut filename");
                    if(filename.empty()) throw std::runtime_error("Shortcut filename is empty");
                    if(action=="shortcut-import") {
                        KeyboardShortcuts::instance()->importFile(filename,KeySource::UserDefined);
                        saveKeyboardShortcuts(); force=true;
                    }
                    else {
                        KeyboardShortcuts::instance()->exportFile(filename);
                    }                }                else if (action == "paste-text") {
                    std::istringstream input(arg);
                    int size=12,antialias=1; std::string color,faceHex,textHex,extra;
                    if (!(input>>size>>antialias>>color>>faceHex>>textHex) || (input>>extra) ||
                        size<1 || size>999 || (antialias!=0 && antialias!=1) ||
                        color.size()!=7 || color[0]!='#' ||
                        color.find_first_not_of("0123456789abcdefABCDEF",1)!=std::string::npos ||
                        faceHex.empty() || faceHex.size()%2 || textHex.empty() || textHex.size()%2)
                        throw std::runtime_error("Invalid text options");
                    auto hexValue=[](char c)->int { if(c>='0'&&c<='9')return c-'0'; if(c>='A'&&c<='F')return c-'A'+10; if(c>='a'&&c<='f')return c-'a'+10; return -1; };
                    auto decodeHex=[&](const std::string& hex,const char* error)->std::string {
                        std::string value; value.reserve(hex.size()/2);
                        for(size_t i=0;i<hex.size();i+=2) { int hi=hexValue(hex[i]),lo=hexValue(hex[i+1]); if(hi<0||lo<0) throw std::runtime_error(error); value.push_back(char((hi<<4)|lo)); }
                        return value;
                    };
                    const std::string face=decodeHex(faceHex,"Invalid font filename");
                    const std::string textValue=decodeHex(textHex,"Invalid text");
                    if(face.empty() || textValue.empty()) throw std::runtime_error("Font and text are required");
                    Params params;
                    const auto sizeText=std::to_string(size);
                    params.set("face",face.c_str()); params.set("text",textValue.c_str());
                    params.set("size",sizeText.c_str()); params.set("antialias",antialias ? "true" : "false");
                    params.set("color",color.c_str());
                    auto cmd=CommandsModule::instance()->getCommandByName("PasteText");
                    if (!cmd) throw std::runtime_error("Insert Text command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Select an editable layer first");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "export-sprite-sheet") {
                    std::istringstream input(arg);
                    int type=3,major=1,border=0,shape=0,inner=0; std::string pathHex,extra;
                    if (!(input>>type>>major>>border>>shape>>inner>>pathHex) || (input>>extra) ||
                        type<1 || type>4 || major<1 || border<0 || border>100 ||
                        shape<0 || shape>100 || inner<0 || inner>100 || pathHex.empty() || pathHex.size()%2)
                        throw std::runtime_error("Invalid sprite sheet export options");
                    auto hexValue=[](char c)->int { if(c>='0'&&c<='9')return c-'0'; if(c>='A'&&c<='F')return c-'A'+10; if(c>='a'&&c<='f')return c-'a'+10; return -1; };
                    std::string filename; filename.reserve(pathHex.size()/2);
                    for(size_t i=0;i<pathHex.size();i+=2) { int hi=hexValue(pathHex[i]),lo=hexValue(pathHex[i+1]); if(hi<0||lo<0) throw std::runtime_error("Invalid export filename"); filename.push_back(char((hi<<4)|lo)); }
                    if(filename.empty()) throw std::runtime_error("Export filename is empty");
                    Params params;
                    const auto typeText=std::to_string(type), majorText=std::to_string(major);
                    const auto borderText=std::to_string(border), shapeText=std::to_string(shape), innerText=std::to_string(inner);
                    params.set("ui","false"); params.set("ask-overwrite","false");
                    params.set("yeguo-type",typeText.c_str()); params.set("yeguo-major",majorText.c_str());
                    params.set("yeguo-border",borderText.c_str()); params.set("yeguo-shape",shapeText.c_str());
                    params.set("yeguo-inner",innerText.c_str()); params.set("yeguo-filename",filename.c_str());
                    auto cmd=CommandsModule::instance()->getCommandByName("ExportSpriteSheet");
                    if (!cmd) throw std::runtime_error("Export Sprite Sheet command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    if (!cmd->isEnabled(ctx)) throw std::runtime_error("Export Sprite Sheet unavailable");
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "import-sprite-sheet") {
                    std::istringstream input(arg);
                    int type=3,x=0,y=0,width=0,height=0,partial=0; std::string extra;
                    if (!(input>>type>>x>>y>>width>>height>>partial) || (input>>extra) ||
                        type<1 || type>4 || x<0 || y<0 || width<1 || height<1 ||
                        (partial!=0 && partial!=1))
                        throw std::runtime_error("Invalid sprite sheet import options");
                    ContextWriter writer(ctx); auto sprite=writer.sprite();
                    if (!sprite) throw std::runtime_error("Open a document first");
                    if (x>=sprite->width() || y>=sprite->height())
                        throw std::runtime_error("Sprite sheet origin outside document");
                    Params params;
                    const auto typeText=std::to_string(type), xText=std::to_string(x), yText=std::to_string(y);
                    const auto widthText=std::to_string(width), heightText=std::to_string(height);
                    params.set("type",typeText.c_str()); params.set("x",xText.c_str()); params.set("y",yText.c_str());
                    params.set("width",widthText.c_str()); params.set("height",heightText.c_str());
                    params.set("partial",partial ? "true" : "false");
                    auto cmd=CommandsModule::instance()->getCommandByName("ImportSpriteSheet");
                    if (!cmd) throw std::runtime_error("Import Sprite Sheet command unavailable");
                    cmd->loadParams(params); ctx->updateFlags();
                    ctx->executeCommand(cmd,params); force=true;
                }                else if (action == "palette-size") {
                    ContextWriter writer(ctx); auto sprite=writer.sprite();
                    if (!sprite) throw std::runtime_error("Open a document first");
                    int ncolors=std::stoi(arg);
                    int limit=sprite->pixelFormat()==IMAGE_INDEXED ? 256 : 4096;
                    if(ncolors<1 || ncolors>limit) throw std::runtime_error("Palette size outside allowed range");
                    frame_t frame=writer.frame();
                    auto palette=sprite->palette(frame)->clone();
                    if (palette->size()!=ncolors) {
                        palette->resize(ncolors);
                        Transaction transaction(ctx,"Palette Size",ModifyDocument);
                        transaction.execute(new cmd::SetPalette(sprite,frame,*palette));
                        transaction.commit();
                        set_current_palette(palette.get(),false);
                        auto view=ColorBar::instance()->getPaletteView(); view->deselect(); view->selectRange(0,0); force=true;
                    }
                }                else if (action == "palette-operation") {
                    if(!doc || !ctx->activeEditor())throw std::runtime_error("Open a document first");
                    auto bar=ColorBar::instance();
                    if(arg=="reverse")bar->yeGuoReverse();
                    else if(arg=="gradient") {int first,last;if(!bar->getPaletteView()->getSelectedRange(first,last)||first==last)throw std::runtime_error("Select at least two palette colors");bar->yeGuoGradient();}
                    else if(arg=="remap") {if(!bar->yeGuoCanRemap())throw std::runtime_error("No pending indexed remap");bar->yeGuoRemap();}
                    else {int channel,ascending;std::string extra;std::istringstream input(arg);if(!(input>>channel>>ascending)||(input>>extra)||channel<0||channel>8||(ascending!=0&&ascending!=1))throw std::runtime_error("Invalid palette operation");bar->yeGuoSort(static_cast<doc::SortPaletteBy>(channel),ascending!=0);}
                    force=true;
                }
                else if (action == "palette-drop") {
                    if(!doc || !ctx->activeEditor())throw std::runtime_error("请先打开一个文档");
                    int first,last,before,copy;std::string extra;std::istringstream input(arg);
                    auto view=ColorBar::instance()->getPaletteView();auto palette=doc->sprite()->palette(ctx->activeEditor()->frame());
                    if(!(input>>first>>last>>before>>copy)||(input>>extra)||first<0||last<first||last>=palette->size()||before<0||before>palette->size()||(copy!=0&&copy!=1))throw std::runtime_error("调色板拖放范围无效");
                    if(copy && palette->size()+(last-first+1)>(doc->sprite()->pixelFormat()==IMAGE_INDEXED ? 256 : 4096))throw std::runtime_error("复制后调色板超出颜色数量上限");
                    view->deselect();view->yeGuoDropColors(first,last,before,copy!=0);force=true;
                }
                else if (action == "palette-editor-begin") {
                    paletteEditorCanImplant=false;
                }
                else if (action == "palette-editor-end") {
                    paletteEditorCanImplant=false;
                }
                else if (action == "palette-editor-apply") {
                    auto document=ctx->activeDocument();
                    auto editor=ctx->activeEditor();
                    auto sprite=editor ? editor->sprite() : nullptr;
                    if(!document || !sprite || !editor) throw std::runtime_error("请先打开一个文档");
                    frame_t frame=editor->frame();
                    unsigned long long expectedDocument=0;
                    int expectedFrame=0,count=0;
                    std::string extra;
                    std::istringstream input(arg);
                    if(!(input>>expectedDocument>>expectedFrame>>count) || expectedDocument!=static_cast<unsigned long long>(document->id()) ||
                       expectedFrame!=int(frame)+1 || count<1 || count>sprite->palette(frame)->size())
                        throw std::runtime_error("调色板编辑状态已变化，请重新选择颜色");
                    auto palette=sprite->palette(frame)->clone();
                    std::vector<bool> seen(palette->size(),false);
                    bool changed=false;
                    for(int i=0;i<count;++i) {
                        int index=0; std::string rgbaHex;
                        if(!(input>>index>>rgbaHex) || index<0 || index>=palette->size() ||
                           rgbaHex.size()!=8 || rgbaHex.find_first_not_of("0123456789abcdefABCDEF")!=std::string::npos ||
                           seen[index])
                            throw std::runtime_error("调色板编辑参数无效");
                        seen[index]=true;
                        unsigned long long rgba=std::stoull(rgbaHex,nullptr,16);
                        auto color=doc::rgba((rgba>>24)&255,(rgba>>16)&255,(rgba>>8)&255,rgba&255);
                        if(palette->getEntry(index)!=color) {
                            palette->setEntry(index,color);
                            changed=true;
                        }
                    }
                    if(input>>extra) throw std::runtime_error("调色板编辑参数包含多余内容");
                    auto paletteView=ColorBar::instance()->getPaletteView();
                    doc::PalettePicks currentSelection;
                    paletteView->getSelectedEntries(currentSelection);
                    if(currentSelection.size()!=palette->size()) currentSelection.resize(palette->size());
                    int currentEntry=paletteView->getSelectedEntry();
                    if(currentSelection.picks()==0 && currentEntry>=0 && currentEntry<currentSelection.size())
                        currentSelection[currentEntry]=true;
                    if(currentSelection.picks()!=count)
                        throw std::runtime_error("调色板选区已变化，请重新选择颜色");
                    for(int i=0;i<int(seen.size());++i)
                        if(seen[i] && !currentSelection[i])
                            throw std::runtime_error("调色板选区已变化，请重新选择颜色");
                    if(changed) {
                        auto now=std::chrono::steady_clock::now();
                        auto undo=document->undoHistory();
                        Cmd* paletteCommand=new cmd::SetPalette(sprite,frame,*palette);
                        CmdSequence* sequence=nullptr;
                        if(paletteEditorCanImplant &&
                           now-paletteEditorLastChange<=std::chrono::milliseconds(250) &&
                           undo->lastExecutedCmd() &&
                           undo->lastExecutedCmd()->label()=="颜色修改")
                            sequence=dynamic_cast<CmdSequence*>(undo->lastExecutedCmd());
                        if(sequence) {
                            sequence->add(paletteCommand);
                            paletteCommand->execute(UIContext::instance());
                        }
                        else {
                            Transaction transaction(ctx,"颜色修改",ModifyDocument);
                            transaction.execute(paletteCommand);
                            transaction.commit();
                        }
                        paletteEditorCanImplant=true;
                        paletteEditorLastChange=now;
                        set_current_palette(palette.get(),false);
                    }
                    force=true;
                }
                else if (action == "palette-entry") {
                    ContextWriter writer(ctx); if(!writer.document()) throw std::runtime_error("Open a document first");
                    std::istringstream input(arg); int index; std::string code; if(!(input>>index>>code) || code.size()!=9 || code[0]!='#' || code.find_first_not_of("0123456789abcdefABCDEF",1)!=std::string::npos) throw std::runtime_error("Invalid palette entry");
                    auto source=writer.sprite()->palette(writer.frame()); if(index<0 || index>source->size() || index>=(writer.sprite()->pixelFormat()==IMAGE_INDEXED ? 256 : 4096)) throw std::runtime_error("Palette index outside range");
                    auto palette=source->clone(); if(index==palette->size()) palette->resize(index+1);
                    auto rgba=std::stoul(code.substr(1),nullptr,16); palette->setEntry(index,doc::rgba((rgba>>24)&255,(rgba>>16)&255,(rgba>>8)&255,rgba&255));
                    Transaction transaction(ctx,"Edit Palette Color"); writer.document()->getApi(transaction).setPalette(writer.sprite(),writer.frame(),palette.get()); transaction.commit(); set_current_palette(palette.get(),false); force=true;
                }
                else if (action == "cel-range") {
                    if(!doc || !ctx->activeEditor()) throw std::runtime_error("Open a document first");
                    int l0,f0,l1,f1; std::istringstream input(arg); if(!(input>>l0>>f0>>l1>>f1))throw std::runtime_error("Invalid cel range");
                    int layers=doc->sprite()->countLayers(); if(std::min(l0,l1)<0 || std::max(l0,l1)>=layers || std::min(f0,f1)<1 || std::max(f0,f1)>int(doc->sprite()->totalFrames()))throw std::runtime_error("Cel range outside document");
                    auto editor=ctx->activeEditor(); if(editor->isMovingPixels())editor->dropMovingPixels(); editor->setLayer(doc->sprite()->indexToLayer(doc::LayerIndex(l1)));editor->setFrame(frame_t(f1-1));
                    auto timeline=App::instance()->mainWindow()->getTimeline();timeline->updateUsingEditor(editor);
                    DocumentRange range;range.startRange(doc::LayerIndex(l0),frame_t(f0-1),DocumentRange::kCels);range.endRange(doc::LayerIndex(l1),frame_t(f1-1));timeline->setYeGuoRange(range);App::instance()->inputChain().prioritize(timeline);force=true;
                }
                else if (action == "preview-play") {
                    auto editor = ctx->activeEditor();
                    auto sprite = editor ? editor->sprite() : nullptr;
                    previewPlaying = (arg == "1" && editor && sprite && sprite->totalFrames() > 1);
                    previewFrame = editor ? editor->frame() : frame_t(-1);
                    if (previewPlaying && sprite)
                        previewNextFrameAt = std::chrono::steady_clock::now() +
                            std::chrono::milliseconds(std::max(1, sprite->frameDuration(previewFrame)));
                    previewLastState = nullptr;
                }
                else if (action == "stop") { if (ctx->activeEditor() && ctx->activeEditor()->isPlaying()) ctx->activeEditor()->stop(); }
                else if (action == "view-center") {
                    auto editor = ctx->activeEditor();
                    if (editor && doc) {
                        // A resize/reparent or numerical zoom can leave the old
                        // scroll origin outside the newly embedded SDL viewport.
                        // Recenter without altering the user's selected zoom.
                        editor->centerInSpritePoint(gfx::Point(
                            doc->sprite()->width() / 2,
                            doc->sprite()->height() / 2));
                    }
                }
                else if (action == "view") view(ctx,arg);
                else if (action == "live") live = arg == "1";
                else if (action == "snapshot") force = true;
                else if (action == "standalone") {
                    embedded = false; live = false; std::ofstream(root / "standalone.flag") << "1";
                    App::instance()->mainWindow()->setMode(MainWindow::NormalMode);
                    App::instance()->mainWindow()->setMenuBarVisibility(true);
                    App::instance()->mainWindow()->setTimelineVisibility(true);
                }
                else if (action == "shutdown-empty" || action == "close") {
                    if(!ctx->documents().empty()) throw std::runtime_error("Close all documents before ending the session");
                    // No document or save prompt can remain at this point. Do not call
                    // the embedded Exit command, which routes back to the host.
                    live=false;
                    App::instance()->mainWindow()->closeWindow(nullptr);
                }
                else throw std::runtime_error("Unknown bridge command");
                reply = lastRequest;
            }
            doc = ctx->activeDocument();
            if (!closingWorkspace && (slowRefresh || force) && live && doc && doc->filename()==pinnedProject && (revision == 0 || force || doc != lastDocument || doc->undoHistory()->currentState() != lastState || ctx->activeEditor()->frame() != lastFrame)) {
                snapshot(doc,ctx->activeEditor()->frame());
                lastDocument = doc; lastState = doc->undoHistory()->currentState(); lastFrame = ctx->activeEditor()->frame();
            }
            if (slowRefresh || handledRequest || force) {
                if (closingWorkspace) {
                    // Write the lightweight state before publishing the acknowledgement.
                    if (handledRequest) exitState(ctx);
                } else {
                    updatePreview(ctx);
                    interfaceState(ctx);
                }
                state(ctx);
            }
        }
        catch (const LockedDocumentException&) { /* wait until the current pencil stroke is committed */ }
        catch (const std::exception& ex) {
            error = ex.what(); reply = lastRequest;
            try { state(ctx); } catch (...) { }
        }
        busy = false;
    }
};
}

