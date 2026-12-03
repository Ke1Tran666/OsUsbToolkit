#!/usr/bin/env bash
# ==============================================================================
# OS USB Toolkit - Linux Post-Install Assistant
# Tự động cài đặt Driver phần cứng & Phần mềm cơ bản sau khi cài đặt Linux
# Hỗ trợ: Ubuntu / Debian / Linux Mint (apt) và Fedora (dnf)
# ==============================================================================

set -euo pipefail

GREEN='\033[0;32m'
YELLOW='\033[1;33m'
CYAN='\033[0;36m'
RED='\033[0;31m'
NC='\033[0m'

if [[ $EUID -ne 0 ]]; then
  echo -e "${YELLOW}[INFO] Script cần quyền sudo để cài đặt driver và phần mềm.${NC}"
  exec sudo bash "$0" "$@"
fi

echo -e "${CYAN}========================================================${NC}"
echo -e "${CYAN}   OS USB TOOLKIT - LINUX POST-INSTALL ASSISTANT        ${NC}"
echo -e "${CYAN}========================================================${NC}"

DISTRO="unknown"
if [[ -f /etc/os-release ]]; then
  source /etc/os-release
  DISTRO="${ID:-unknown}"
  echo -e "${GREEN}[OK] Phát hiện hệ điều hành: ${PRETTY_NAME:-$DISTRO}${NC}"
fi

install_drivers() {
  echo -e "\n${CYAN}[1/2] Đang kiểm tra và cài đặt Driver phần cứng...${NC}"
  if command -v apt-get >/dev/null 2>&1; then
    apt-get update -y
    apt-get install -y linux-firmware pciutils usbutils curl wget
    if command -v ubuntu-drivers >/dev/null 2>&1; then
      echo -e "${YELLOW}-> Chạy ubuntu-drivers autoinstall...${NC}"
      ubuntu-drivers autoinstall || true
    else
      apt-get install -y ubuntu-drivers-common >/dev/null 2>&1 || true
      if command -v ubuntu-drivers >/dev/null 2>&1; then
        ubuntu-drivers autoinstall || true
      fi
    fi
    echo -e "${GREEN}[OK] Đã hoàn tất bước cập nhật driver & firmware (APT).${NC}"
  elif command -v dnf >/dev/null 2>&1; then
    dnf upgrade --refresh -y || true
    dnf install -y linux-firmware pciutils usbutils curl wget
    echo -e "${GREEN}[OK] Đã hoàn tất bước cập nhật firmware & kernel (DNF).${NC}"
  else
    echo -e "${RED}[WARN] Không nhận diện được trình quản lý gói apt hoặc dnf.${NC}"
  fi
}

install_basic_software() {
  echo -e "\n${CYAN}[2/2] Đang cài đặt bộ phần mềm cơ bản...${NC}"
  echo "Các gói mặc định: Firefox/Chromium, LibreOffice, VLC, p7zip, IBus-Bamboo (gõ tiếng Việt), Flatpak"
  read -r -p "Bạn có muốn tiếp tục cài bộ phần mềm cơ bản không? [Y/n]: " confirm
  confirm=${confirm:-Y}
  if [[ ! "$confirm" =~ ^[Yy]$ ]]; then
    echo "Đã bỏ qua bước cài phần mềm."
    return
  fi

  if command -v apt-get >/dev/null 2>&1; then
    apt-get install -y firefox libreoffice vlc p7zip-full p7zip-rar gparted flatpak git htop || true
    # Bộ gõ tiếng Việt IBus-Bamboo cho Ubuntu/Mint
    if command -v add-apt-repository >/dev/null 2>&1; then
      add-apt-repository -y ppa:bamboo-engine/ibus-bamboo || true
      apt-get update -y || true
      apt-get install -y ibus ibus-bamboo || true
    fi
  elif command -v dnf >/dev/null 2>&1; then
    dnf install -y firefox libreoffice vlc p7zip p7zip-plugins flatpak git htop || true
  fi

  if command -v flatpak >/dev/null 2>&1; then
    flatpak remote-add --if-not-exists flathub https://flathub.org/repo/flathub.flatpakrepo || true
  fi
  echo -e "${GREEN}[OK] Đã hoàn tất cài đặt phần mềm cơ bản!${NC}"
}

install_drivers
install_basic_software

echo -e "\n${GREEN}========================================================${NC}"
echo -e "${GREEN}   HOÀN TẤT! Khuyến nghị khởi động lại máy (reboot).    ${NC}"
echo -e "${GREEN}========================================================${NC}"
