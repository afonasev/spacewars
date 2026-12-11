"""Focused native-view packaging contracts, without Unity or publication."""
import importlib.util
import pathlib
import plistlib
import struct
import tempfile
import xml.etree.ElementTree as ET
import unittest
from unittest.mock import patch

path=pathlib.Path(__file__).parent/'native-release/package.py'
spec=importlib.util.spec_from_file_location('launcher_package',path)
package=importlib.util.module_from_spec(spec);spec.loader.exec_module(package)

class LauncherPackaging(unittest.TestCase):
    def test_windows_view_is_exact_utf8_script_without_extra_runtime(self):
        with tempfile.TemporaryDirectory() as temp,patch.object(package,'run') as run:
            root=pathlib.Path(temp);package.build_launcher_view(root,'windows-x64')
            source=package.ROOT/'tools/native-release/launcher/LauncherView.ps1'
            self.assertEqual((root/'LauncherView.ps1').read_bytes(),source.read_bytes())
            layout=source.with_suffix('.xaml')
            self.assertEqual((root/layout.name).read_bytes(),layout.read_bytes())
            self.assertTrue(source.read_bytes().startswith(b'\xef\xbb\xbf'))
            self.assertEqual((root/'LauncherCover.png').read_bytes(),(package.ROOT/'landing/hero.png').read_bytes())
            icon=package.ROOT/'tools/native-release/icons/Spacewars.ico'
            self.assertEqual((root/icon.name).read_bytes(),icon.read_bytes())
            run.assert_not_called()
    def test_windows_panorama_has_source_pixels_at_supported_scales(self):
        launcher = package.ROOT/'tools/native-release/launcher'
        window = ET.parse(launcher/'LauncherView.xaml').getroot()
        ns = {'ui': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
        layout = window.find('ui:Grid', ns)
        footer = layout.findall('ui:Grid.RowDefinitions/ui:RowDefinition', ns)[1]
        width = int(layout.attrib['Width'])
        height = int(layout.attrib['Height']) - int(footer.attrib['Height'])
        cover = layout.find('.//ui:Image[@Name="Cover"]', ns)
        self.assertEqual(cover.attrib['Stretch'], 'UniformToFill')
        self.assertIsNotNone(layout.find('.//ui:TextBlock[@Text="SPACEWARS"]', ns))
        self.assertIsNotNone(layout.find('.//ui:TextBlock[@Name="VersionLabel"]', ns))
        with (package.ROOT/'landing/hero.png').open('rb') as image:
            header = image.read(24)
        self.assertEqual(header[:8], b'\x89PNG\r\n\x1a\n')
        source_width, source_height = struct.unpack('>II', header[16:24])
        for scale in (1.25, 1.5, 1.75, 2):
            with self.subTest(scale=scale):
                self.assertGreaterEqual(source_width, width*scale)
                self.assertGreaterEqual(source_height, height*scale)

    def test_mac_compiles_universal_view_and_seals_complete_bundle(self):
        with tempfile.TemporaryDirectory() as temp,patch.object(package,'run') as run:
            root=pathlib.Path(temp);package.build_launcher_view(root,'macos-universal')
            commands=[x.args[0] for x in run.call_args_list]
            compile=commands[0]
            self.assertEqual(compile.count('-arch'),2)
            self.assertIn('arm64',compile);self.assertIn('x86_64',compile)
            self.assertEqual(compile[-1],root/'LauncherView.app/Contents/MacOS/LauncherView')
            contents=root/'LauncherView.app/Contents'
            info=plistlib.loads((contents/'Info.plist').read_bytes())
            self.assertEqual(info['LSMinimumSystemVersion'],'11.0')
            self.assertEqual(info['CFBundleIconFile'],'Spacewars.icns')
            icon=(contents/'Resources'/info['CFBundleIconFile']).read_bytes()
            self.assertEqual(icon,(package.ROOT/'tools/native-release/icons/Spacewars.icns').read_bytes())
            game_icon=package.ROOT/'unity/Assets/Spacewars/Content/Brand/Icon.png'
            self.assertIn(game_icon.read_bytes(),icon)
            self.assertEqual((contents/'Resources/LauncherCover.png').read_bytes(),(package.ROOT/'landing/hero.png').read_bytes())
            self.assertEqual(commands[1],['codesign','--force','--sign','-',root/'LauncherView.app'])
