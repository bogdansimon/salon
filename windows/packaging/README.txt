Salon for Windows - test build

INSTALL
  1. Unzip this folder (right-click the zip > Extract All).
  2. Double-click Install.cmd. Choose Yes when Windows asks for administrator approval:
     it trusts this build's test certificate.
  3. Salon starts and its icon appears in the notification area by the clock.

  If Windows says it protected your PC, choose More info > Run anyway.
  Installing a newer build the same way upgrades Salon and keeps its settings and collection.

UNINSTALL
  Double-click Uninstall.cmd. It removes Salon, its data and the test certificates.

REQUIREMENTS
  Windows 10 version 1809 (build 17763) or later, or Windows 11, on an x64 or Arm64 PC.
  Nothing else: .NET and the Windows App SDK are inside the package.
  On Windows 10 before version 2004, allow sideloaded apps first
  (Settings > Update & Security > For developers > Sideload apps).

WHAT IS IN THIS FOLDER
  Salon_x64.msix, Salon_arm64.msix  the app, signed with a test certificate made for this build
  SalonTest.cer                      that certificate (public part only)
  Install.cmd, install.ps1           install or upgrade
  Uninstall.cmd                      remove

Source and the latest builds: https://github.com/bogdansimon/salon
