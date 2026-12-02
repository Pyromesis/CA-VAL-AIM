from __future__ import annotations

import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import unittest
from datetime import datetime, timedelta
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / "tools/store/package-itch.ps1"
CAMPAIGN = json.loads(
    (ROOT / "tools/media/shorts_campaign.json").read_text(encoding="utf-8")
)


class ItchPackageTests(unittest.TestCase):
    def make_fixture(self, root: Path, verified: bool) -> tuple[Path, Path, Path]:
        (root / "tools/store").mkdir(parents=True)
        (root / "tools/media").mkdir(parents=True)
        shutil.copy2(SCRIPT, root / "tools/store/package-itch.ps1")
        shutil.copy2(
            ROOT / "tools/media/shorts_campaign.json",
            root / "tools/media/shorts_campaign.json",
        )
        shutil.copy2(
            ROOT / "tools/media/shorts_build.py", root / "tools/media/shorts_build.py"
        )
        gallery = root / "docs/screenshots/v2.17"
        gallery.mkdir(parents=True)
        for index in range(12):
            (gallery / f"{index + 1:02}.jpg").write_bytes(b"x" * 10_001)
        store = root / "dist-store"
        store.mkdir()
        for name in (
            "CA-VAL-AIM-trailer.mp4",
            "CA-VAL-AIM-cover.png",
            "CA-VAL-AIM-itchio-publishing-guide.docx",
            "subtitles_af_heart.srt",
        ):
            (store / name).write_bytes(b"fixture")
        for name in (
            "CA-VAL-AIM-youtube-thumbnail.png",
            "CA-VAL-AIM-youtube-title.txt",
            "CA-VAL-AIM-youtube-description.txt",
            "CA-VAL-AIM-youtube-upload-guide.md",
            "CA-VAL-AIM-youtube-thumbnail-design.md",
        ):
            (store / name).write_bytes(b"youtube fixture")
        setup = root / "fixture/CA-VAL-AIM-2.17.0-Setup.exe"
        setup.parent.mkdir()
        setup.write_bytes(b"fixture installer")
        campaign = store / "campaign"
        campaign.mkdir()
        for video in CAMPAIGN["videos"]:
            filename = video["filename"]
            (campaign / filename).write_bytes(b"verified video")
            (campaign / f"{Path(filename).stem}.srt").write_text(
                "fixture", encoding="utf-8"
            )
        (campaign / "campaign-plan.md").write_text("fixture", encoding="utf-8")
        (campaign / "verification.md").write_text("fixture", encoding="utf-8")
        (campaign / "verification.json").write_text(
            json.dumps(
                {
                    "all_passed": verified,
                    "visual_review": "completed" if verified else "pending",
                    "videos": [
                        {
                            "id": video["id"],
                            "all_passed": verified,
                            "file": f"dist-store/campaign/{video['filename']}",
                            "sha256": hashlib.sha256(
                                (campaign / video["filename"]).read_bytes()
                            ).hexdigest(),
                            "srt_sha256": hashlib.sha256(
                                (
                                    campaign / f"{Path(video['filename']).stem}.srt"
                                ).read_bytes()
                            ).hexdigest(),
                        }
                        for video in CAMPAIGN["videos"]
                    ],
                }
            ),
            encoding="utf-8",
        )
        (campaign / "_work").mkdir()
        (campaign / "_work/stale.txt").write_text("do not ship", encoding="utf-8")
        (campaign / "rejected.mp4").write_bytes(b"do not ship")
        destination = root / "delivery"
        return root / "tools/store/package-itch.ps1", setup, destination

    def run_package(
        self, script: Path, setup: Path, destination: Path
    ) -> subprocess.CompletedProcess[str]:
        return subprocess.run(
            [
                "powershell",
                "-NoProfile",
                "-ExecutionPolicy",
                "Bypass",
                "-File",
                str(script),
                "-Destination",
                str(destination),
                "-SetupPath",
                str(setup),
            ],
            text=True,
            encoding="utf-8",
            errors="replace",
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=60,
        )

    def test_package_copies_only_the_five_verified_campaign_deliverables(self) -> None:
        # Omitting Campaign/, copying _work, or accepting an extra rejected MP4 must fail.
        temp_root = Path(
            os.environ.get(
                "OPENCODE_TEMP", r"C:\Users\berna\AppData\Local\Temp\opencode"
            )
        )
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="itch-package-", dir=temp_root) as temp:
            script, setup, destination = self.make_fixture(Path(temp), verified=True)
            result = self.run_package(script, setup, destination)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            for video in CAMPAIGN["videos"]:
                filename = video["filename"]
                with self.subTest(deliverable=filename):
                    self.assertTrue((destination / "Campaign" / filename).is_file())
                    self.assertTrue(
                        (
                            destination / "Campaign" / f"{Path(filename).stem}.srt"
                        ).is_file()
                    )
            for name in ("campaign-plan.md", "verification.md", "verification.json"):
                self.assertTrue((destination / "Campaign" / name).is_file())
            self.assertFalse((destination / "Campaign/_work").exists())
            self.assertFalse((destination / "Campaign/rejected.mp4").exists())
            self.assertTrue(
                (destination / "CA-VAL-AIM-youtube-thumbnail.png").is_file()
            )
            self.assertTrue(
                (destination / "CA-VAL-AIM-youtube-description.txt").is_file()
            )
            checksums = (destination / "SHA256SUMS.txt").read_text(encoding="utf-8")
            self.assertIn("Campaign/01-sensitivity.mp4", checksums)
            self.assertNotIn("_work", checksums)

    def test_package_rejects_unverified_campaign_before_creating_delivery(self) -> None:
        # A missing all_passed or pending visual review must stop packaging, not
        # merely print a warning while producing a seemingly complete folder.
        temp_root = Path(
            os.environ.get(
                "OPENCODE_TEMP", r"C:\Users\berna\AppData\Local\Temp\opencode"
            )
        )
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="itch-package-", dir=temp_root) as temp:
            script, setup, destination = self.make_fixture(Path(temp), verified=False)
            result = self.run_package(script, setup, destination)
            self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertFalse(destination.exists())

    def test_package_rejects_verification_older_than_campaign_outputs(self) -> None:
        # Editing or replacing media after verification must invalidate the package,
        # even when the old verification file still says all_passed/completed.
        temp_root = Path(
            os.environ.get(
                "OPENCODE_TEMP", r"C:\Users\berna\AppData\Local\Temp\opencode"
            )
        )
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="itch-package-", dir=temp_root) as temp:
            script, setup, destination = self.make_fixture(Path(temp), verified=True)
            stale = datetime.now() - timedelta(days=1)
            verification = Path(temp) / "dist-store/campaign/verification.json"
            os.utime(verification, (stale.timestamp(), stale.timestamp()))
            result = self.run_package(script, setup, destination)
            self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertFalse(destination.exists())

    def test_package_rejects_replaced_media_with_an_unchanged_timestamp(self) -> None:
        # Timestamp freshness alone cannot prove that the packaged bytes are the
        # exact bytes reviewed. Preserve the old mtime to require SHA-256 binding.
        temp_root = Path(
            os.environ.get(
                "OPENCODE_TEMP", r"C:\Users\berna\AppData\Local\Temp\opencode"
            )
        )
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="itch-package-", dir=temp_root) as temp:
            script, setup, destination = self.make_fixture(Path(temp), verified=True)
            media = Path(temp) / "dist-store/campaign/01-sensitivity.mp4"
            original = media.stat()
            media.write_bytes(b"tampered video")
            os.utime(media, ns=(original.st_atime_ns, original.st_mtime_ns))
            result = self.run_package(script, setup, destination)
            self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn("SHA-256", result.stdout + result.stderr)
            self.assertFalse(destination.exists())


if __name__ == "__main__":
    unittest.main(verbosity=2)
