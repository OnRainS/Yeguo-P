#pragma once
#include <chrono>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <string>
#include <stdexcept>
#include <mutex>
#include <vector>
#include <system_error>
#include <thread>


namespace app {
#ifdef _WIN32
void yeguo_pump_sent_windows_messages();
#endif

inline bool yeguo_embedded_session() {
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  if (!session || !*session) return false;
  const auto root = std::filesystem::u8path(session);
  return !std::filesystem::exists(root / "standalone.flag");
}

inline std::string yeguo_hex_utf8(const std::string& value) {
  static const char digits[] = "0123456789ABCDEF";
  std::string encoded;
  encoded.reserve(value.size() * 2);
  for (unsigned char byte : value) {
    encoded.push_back(digits[byte >> 4]);
    encoded.push_back(digits[byte & 0x0f]);
  }
  return encoded;
}

inline std::vector<std::string> yeguo_read_protocol_lines(const std::filesystem::path& path) {
  std::ifstream in(path, std::ios::binary);
  std::vector<std::string> result;
  std::string line;
  while (std::getline(in, line)) {
    if (!line.empty() && line.back() == '\r') line.pop_back();
    result.push_back(line);
  }
  return result;
}

inline bool yeguo_write_protocol_file(const std::filesystem::path& target,
                                      const std::string& contents) {
  static std::mutex writeMutex;
  std::lock_guard<std::mutex> lock(writeMutex);
  auto temp = target;
  temp += ".tmp";
  {
    std::ofstream out(temp, std::ios::binary | std::ios::trunc);
    if (!out) return false;
    out.write(contents.data(), static_cast<std::streamsize>(contents.size()));
    if (!out) return false;
  }
  std::error_code ec;
  std::filesystem::remove(target, ec);
  ec.clear();
  std::filesystem::rename(temp, target, ec);
  if (ec) {
    std::filesystem::remove(temp, ec);
    return false;
  }
  return true;
}
inline bool request_yeguo_dialog(const char* dialogId, int width, int height) {
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  if (!session || !dialogId || !*dialogId) return false;
  const auto root = std::filesystem::u8path(session);
  if (std::filesystem::exists(root / "standalone.flag")) return false;

  const auto target = root / "dialog-request.txt";
  auto temp = target;
  temp += ".tmp";
  const auto nonce = std::chrono::steady_clock::now().time_since_epoch().count();
  {
    std::ofstream out(temp, std::ios::binary | std::ios::trunc);
    if (!out) return false;
    out << nonce << "\n" << dialogId << "\n" << width << "\n" << height << "\n";
    if (!out) return false;
  }

  std::error_code ec;
  std::filesystem::remove(target, ec);
  ec.clear();
  std::filesystem::rename(temp, target, ec);
  if (ec) {
    std::filesystem::remove(temp, ec);
    return false;
  }
  return true;
}

// Alert::show is synchronous, so wait for the Avalonia host to return a button index.
// The native editor and the YeGuo host are separate processes; this does not block the
// host's UI thread that owns the actual dialog.
inline bool request_yeguo_alert(const std::string& formatted, int* result) {
  if (!result || !yeguo_embedded_session()) return false;
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  const auto root = std::filesystem::u8path(session);
  const auto target = root / "alert-request.txt";
  auto temp = target;
  temp += ".tmp";
  const auto nonce = std::chrono::steady_clock::now().time_since_epoch().count();
  const std::string id = std::to_string(nonce);
  {
    std::ofstream out(temp, std::ios::binary | std::ios::trunc);
    if (!out) return false;
    out << id << "\n" << yeguo_hex_utf8(formatted) << "\n";
    if (!out) return false;
  }

  std::error_code ec;
  std::filesystem::remove(target, ec);
  ec.clear();
  std::filesystem::rename(temp, target, ec);
  if (ec) {
    std::filesystem::remove(temp, ec);
    return false;
  }

  const auto responsePath = root / "alert-response.txt";
  while (yeguo_embedded_session()) {
    std::ifstream in(responsePath, std::ios::binary);
    std::string responseId, responseValue;
    if (in && std::getline(in, responseId) && std::getline(in, responseValue)) {
      if (!responseId.empty() && responseId.back() == '\r') responseId.pop_back();
      if (!responseValue.empty() && responseValue.back() == '\r') responseValue.pop_back();
      if (responseId == id) {
        try { *result = std::stoi(responseValue); }
        catch (...) { *result = 0; }
        in.close();
        std::filesystem::remove(responsePath, ec);
        return true;
      }
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
  return false;
}

// Unified progress protocol used by native jobs and filters.
inline std::string begin_yeguo_progress(const std::string& name) {
  if (!yeguo_embedded_session()) return {};
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  const auto root = std::filesystem::u8path(session);
  const std::string id = std::to_string(std::chrono::steady_clock::now().time_since_epoch().count());
  const std::string state = id + "\nrunning\n0\n" + yeguo_hex_utf8(name) + "\n";
  if (!yeguo_write_protocol_file(root / "progress-state.txt", state))
    throw std::runtime_error("Cannot create YeGuo progress window");
  return id;
}

inline void update_yeguo_progress(const std::string& id,
                                  const std::string& name,
                                  double progress,
                                  const char* status) {
  if (id.empty() || !yeguo_embedded_session()) return;
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  const auto root = std::filesystem::u8path(session);
  const std::string state = id + "\n" + (status ? status : "running") + "\n" +
      std::to_string(progress) + "\n" + yeguo_hex_utf8(name) + "\n";
  (void)yeguo_write_protocol_file(root / "progress-state.txt", state);
}

inline bool yeguo_progress_cancelled(const std::string& id) {
  if (id.empty() || !yeguo_embedded_session()) return false;
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  const auto lines = yeguo_read_protocol_lines(std::filesystem::u8path(session) / "progress-cancel.txt");
  return !lines.empty() && lines[0] == id;
}

inline bool request_yeguo_options(const char* kind,
                                  std::vector<int>& values,
                                  bool& accepted) {
  if (!yeguo_embedded_session()) return false;
  if (!kind || (std::string(kind) != "gif" && std::string(kind) != "jpeg" &&
                std::string(kind) != "webp") || values.empty() || values.size() > 8)
    throw std::runtime_error("Invalid YeGuo export options request");
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  const auto root = std::filesystem::u8path(session);
  const std::string id = std::to_string(std::chrono::steady_clock::now().time_since_epoch().count());
  std::string request = id + "\n" + kind + "\n" + std::to_string(values.size()) + "\n";
  for (int value : values) request += std::to_string(value) + "\n";
  if (!yeguo_write_protocol_file(root / "options-request.txt", request))
    throw std::runtime_error("Cannot create YeGuo export options window");

  const auto responsePath = root / "options-response.txt";
  while (yeguo_embedded_session()) {
    const auto response = yeguo_read_protocol_lines(responsePath);
    if (response.size() >= 3 && response[0] == id) {
      accepted = response[1] == "ok";
      if (accepted) {
        int count = 0;
        try { count = std::stoi(response[2]); } catch (...) { count = 0; }
        if (count < 1 || count > 8 || response.size() < static_cast<size_t>(count + 3))
          throw std::runtime_error("Invalid YeGuo export options response");
        std::vector<int> updated;
        for (int i = 0; i < count; ++i) {
          try { updated.push_back(std::stoi(response[static_cast<size_t>(i + 3)])); }
          catch (...) { throw std::runtime_error("Invalid YeGuo export option value"); }
        }
        values = std::move(updated);
      }
      else {
        values.clear();
      }
      std::error_code ignored;
      std::filesystem::remove(responsePath, ignored);
      return true;
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
  accepted = false;
  return true;
}
// Route app::show_file_selector through the YeGuo host in embedded mode.
// The host runs in a separate process, so its modal picker can respond while this call waits.
inline std::string yeguo_unhex_utf8(const std::string& value) {
  if (value.size() % 2 != 0) throw std::runtime_error("Invalid YeGuo file picker response");
  auto nibble = [](char c) -> unsigned char {
    if (c >= '0' && c <= '9') return static_cast<unsigned char>(c - '0');
    if (c >= 'A' && c <= 'F') return static_cast<unsigned char>(c - 'A' + 10);
    if (c >= 'a' && c <= 'f') return static_cast<unsigned char>(c - 'a' + 10);
    throw std::runtime_error("Invalid YeGuo file picker response");
  };
  std::string decoded;
  decoded.reserve(value.size() / 2);
  for (size_t i = 0; i < value.size(); i += 2)
    decoded.push_back(static_cast<char>((nibble(value[i]) << 4) | nibble(value[i + 1])));
  return decoded;
}

// Called by app::show_file_selector. This bridge is synchronous to its caller,
// while the Avalonia host owns the picker on its own UI thread.
inline bool request_yeguo_file_picker(const std::string& title,
                                      const std::string& initialPath,
                                      const std::string& showExtensions,
                                      bool isSave,
                                      std::string& selectedPath,
                                      bool withResizeOptions = false,
                                      double initialScale = 1.0,
                                      double* selectedScale = nullptr) {
  if (!yeguo_embedded_session()) return false;
  const char* session = std::getenv("YEGUO_SESSION_DIR");
  const auto root = std::filesystem::u8path(session);
  const std::string id = std::to_string(std::chrono::steady_clock::now().time_since_epoch().count());
  const std::string request = id + "\n" + (isSave ? "save\n" : "open\n") +
      yeguo_hex_utf8(title) + "\n" + yeguo_hex_utf8(initialPath) + "\n" +
      yeguo_hex_utf8(showExtensions) + "\n" + (withResizeOptions ? "1" : "0") + "\n" +
      std::to_string(initialScale) + "\n";
  if (!yeguo_write_protocol_file(root / "file-picker-request.txt", request))
    throw std::runtime_error("Cannot create YeGuo file picker");

  const auto responsePath = root / "file-picker-response.txt";
  while (yeguo_embedded_session()) {
#ifdef _WIN32
    // The Avalonia host and embedded SDL window use different threads in the
    // same process. Windows' modal picker sends synchronous WM_ENABLE/focus
    // messages to the editor. Service sent Win32 messages without consuming
    // queued input or reentering LibreSprite command dispatch.
    yeguo_pump_sent_windows_messages();
#endif
    const auto response = yeguo_read_protocol_lines(responsePath);
    if (response.size() >= 2 && response[0] == id) {
      if (response[1] == "-") {
        selectedPath.clear();
      }
      else {
        selectedPath = yeguo_unhex_utf8(response[1]);
        if (selectedScale && response.size() >= 3) {
          try {
            const double parsed = std::stod(response[2]);
            if (parsed >= 0.25 && parsed <= 9.0) *selectedScale = parsed;
          }
          catch (...) { }
        }
      }
      std::error_code ignored;
      std::filesystem::remove(responsePath, ignored);
      return true;
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
  selectedPath.clear();
  return true;
}
} // namespace app
