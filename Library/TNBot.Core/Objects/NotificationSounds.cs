using System.IO;
using System.Media;
using System.Text.RegularExpressions;

namespace TNBot.Core.Objects
{
    /// <summary>
    /// Used for different sound notifications
    /// </summary>
    public class NotificationSounds
    {
        #region Unique in range

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayAlarmUniqueInRange = false;

        /// <summary>
        ///     Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathAlarmUniqueInRange = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerAlarmUniqueInRange;

        #endregion

        #region General unique appeared

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmGeneral = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmGeneral = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmGeneral;

        /// <summary>
        /// Regex for unique alarm
        /// </summary>
        public Regex RegexUniqueAlarmGeneral;

        #endregion

        #region Tiger Girl

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmTigerGirl = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmTigerGirl = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmTigerGirl;

        #endregion

        #region Cerberus

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmCerberus = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmCerberus = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmCerberus;

        #endregion

        #region Captain Ivy

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmCaptainIvy = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmCaptainIvy = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmIvy;

        #endregion

        #region Uruchi

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmUruchi = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmUruchi = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmUruchi;

        #endregion

        #region Isyutaru

        /// <summary>
        ///    Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmIsyutaru = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmIsyutaru = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmIsyutaru;

        #endregion

        #region Isyutaru

        /// <summary>
        ///     Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmLordYarkan = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmLordYarkan = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmLordYarkan;

        #endregion

        #region Demon Shaitan

        /// <summary>
        ///     Auxiliary variable to play sound if unique appeared.
        /// </summary>
        public bool PlayUniqueAlarmDemonShaitan = false;

        /// <summary>
        /// Auxiliary variable path to sound file (.wav)
        /// </summary>
        public string PathUniqueAlarmDemonShaitan = string.Empty;

        /// <summary>
        ///     Player to play sound if unqiue appeared
        /// </summary>
        private SoundPlayer _playerUniqueAlarmDemonShaitan;

        #endregion

        /// <summary>
        /// Constructor
        /// </summary>
        public NotificationSounds() { }

        /// <summary>
        ///     Plays sound if unique spotted
        /// </summary>
        public void PlayUniqueInRange()
        {
            if (PlayAlarmUniqueInRange)
            {
                // Play sound
                _playerAlarmUniqueInRange?.Play();
            }
        }

        /// <summary>
        ///     Plays sound if unique appeared
        /// </summary>
        /// <param name="name">Name of unique</param>
        public void PlayUniqueAppeared(string name)
        {
            // Tiger Girl
            if (PlayUniqueAlarmTigerGirl)
            {
                if (Regex.IsMatch(name, "Tiger Girl", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmTigerGirl?.Play();
                    return;
                }
            }

            // Cerberus
            if (PlayUniqueAlarmCerberus)
            {
                if (Regex.IsMatch(name, "Cerberus", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmCerberus?.Play();
                    return;
                }
            }

            // Captain Ivy
            if (PlayUniqueAlarmCaptainIvy)
            {
                if (Regex.IsMatch(name, "Captain Ivy", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmIvy?.Play();
                    return;
                }
            }

            // Uruchi
            if (PlayUniqueAlarmUruchi)
            {
                if (Regex.IsMatch(name, "Uruchi", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmUruchi?.Play();
                    return;
                }
            }

            // Isyutaru
            if (PlayUniqueAlarmIsyutaru)
            {
                if (Regex.IsMatch(name, "Isyutaru", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmIsyutaru?.Play();
                    return;
                }
            }

            // Lord Yarkan
            if (PlayUniqueAlarmLordYarkan)
            {
                if (Regex.IsMatch(name, "Lord Yarkan", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmLordYarkan?.Play();
                    return;
                }
            }

            // Demon Shaitan
            if (PlayUniqueAlarmDemonShaitan)
            {
                if (Regex.IsMatch(name, "Demon Shaitan", RegexOptions.IgnoreCase))
                {
                    _playerUniqueAlarmDemonShaitan?.Play();
                    return;
                }
            }

            // General
            if (PlayUniqueAlarmGeneral)
            {
                if (RegexUniqueAlarmGeneral.IsMatch(name))
                {
                    _playerUniqueAlarmGeneral?.Play();
                }
            }
        }

        /// <summary>
        ///     Updates the player settings regarding notification sounds
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        public void UpdatePlayerSettings(string key, object value)
        {
            if (null == value)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }

            if (value is string stingValue)
            {
                PlayerConfig.Set(key, stingValue);
                UpdateSoundPlayerString(key, stingValue);
            }
            else if (value is bool boolValue)
            {
                PlayerConfig.Set(key, boolValue);
                UpdateSoundPlayerBool(key, boolValue);
            }
        }

        /// <summary>
        ///     Updates if player should play
        /// </summary>
        /// <param name="key">Key</param>
        /// <param name="play">Play</param>
        private void UpdateSoundPlayerBool(string key, bool play)
        {
            // Unique in range
            if (key.Equals("TNBot.Sounds.PlayAlarmUniqueInRange"))
            {
                PlayAlarmUniqueInRange = play;
            }

            // Tiger Girl
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmTigerGirl"))
            {
                PlayUniqueAlarmTigerGirl = play;
            }

            // Cerberus
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmCerberus"))
            {
                PlayUniqueAlarmCerberus = play;
            }

            // Captain Ivy
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmCaptainIvy"))
            {
                PlayUniqueAlarmCaptainIvy = play;
            }

            // Uruchi
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmUruchi"))
            {
                PlayUniqueAlarmUruchi = play;
            }

            // Isyutaru
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmIsyutaru"))
            {
                PlayUniqueAlarmIsyutaru = play;
            }

            // Lord Yarkan
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmLordYarkan"))
            {
                PlayUniqueAlarmLordYarkan = play;
            }

            // Demon Shaitan
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmDemonShaitan"))
            {
                PlayUniqueAlarmDemonShaitan = play;
            }

            // General
            if (key.Equals("TNBot.Sounds.PlayUniqueAlarmGeneral"))
            {
                PlayUniqueAlarmGeneral = play;
            }
        }

        /// <summary>
        ///     Updates path + player
        /// </summary>
        /// <param name="key">Key</param>
        /// <param name="path">Path</param>
        private void UpdateSoundPlayerString(string key, string path)
        {
            // Unique in range
            if (key.Equals("TNBot.Sounds.PathAlarmUniqueInRange"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathAlarmUniqueInRange = path;
                        _playerAlarmUniqueInRange ??= new();
                        _playerAlarmUniqueInRange.SoundLocation = path;
                    }
                }
            }

            // Tiger Girl
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmTigerGirl"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmTigerGirl = path;
                        _playerUniqueAlarmTigerGirl ??= new();
                        _playerUniqueAlarmTigerGirl.SoundLocation = path;
                    }
                }
            }

            // Cerberus
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmCerberus"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmCerberus = path;
                        _playerUniqueAlarmCerberus ??= new();
                        _playerUniqueAlarmCerberus.SoundLocation = path;
                    }
                }
            }

            // Captain Ivy
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmCaptainIvy"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmCaptainIvy = path;
                        _playerUniqueAlarmIvy ??= new();
                        _playerUniqueAlarmIvy.SoundLocation = path;
                    }
                }
            }

            // Uruchi
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmUruchi"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmUruchi = path;
                        _playerUniqueAlarmUruchi ??= new();
                        _playerUniqueAlarmUruchi.SoundLocation = path;
                    }
                }
            }

            // Isyutaru
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmIsyutaru"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmIsyutaru = path;
                        _playerUniqueAlarmIsyutaru ??= new();
                        _playerUniqueAlarmIsyutaru.SoundLocation = path;
                    }
                }
            }

            // Lord Yarkan
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmLordYarkan"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmLordYarkan = path;
                        _playerUniqueAlarmLordYarkan ??= new();
                        _playerUniqueAlarmLordYarkan.SoundLocation = path;
                    }
                }
            }

            // Demon Shaitan
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmDemonShaitan"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmDemonShaitan = path;
                        _playerUniqueAlarmDemonShaitan ??= new();
                        _playerUniqueAlarmDemonShaitan.SoundLocation = path;
                    }
                }
            }

            // General
            if (key.Equals("TNBot.Sounds.PathUniqueAlarmGeneral"))
            {
                if (false == string.IsNullOrWhiteSpace(path))
                {
                    if (File.Exists(path))
                    {
                        PathUniqueAlarmGeneral = path;
                        _playerUniqueAlarmGeneral ??= new();
                        _playerUniqueAlarmGeneral.SoundLocation = path;
                    }
                }
            }

            // Regex
            if (key.Equals("TNBot.Sounds.RegexUniqueAlarmGeneral"))
            {
                try
                {
                    RegexUniqueAlarmGeneral = new Regex(path);
                }
                catch
                {
                    RegexUniqueAlarmGeneral = new Regex("^.*$");
                }
            }
        }

        /// <summary>
        ///     Loads all player settings regarding notification sounds
        /// </summary>
        public void LoadPlayerSettings()
        {
            // Unique in range
            PlayAlarmUniqueInRange = PlayerConfig.Get("TNBot.Sounds.PlayAlarmUniqueInRange", false);
            PathAlarmUniqueInRange = PlayerConfig.Get("TNBot.Sounds.PathAlarmUniqueInRange", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathAlarmUniqueInRange))
            {
                if (File.Exists(PathAlarmUniqueInRange))
                {
                    _playerAlarmUniqueInRange ??= new();
                    _playerAlarmUniqueInRange.SoundLocation = PathAlarmUniqueInRange;
                }
            }

            // Tiger Girl
            PlayUniqueAlarmTigerGirl = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmTigerGirl", false);
            PathUniqueAlarmTigerGirl = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmTigerGirl", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmTigerGirl))
            {
                if (File.Exists(PathUniqueAlarmTigerGirl))
                {
                    _playerUniqueAlarmTigerGirl ??= new();
                    _playerUniqueAlarmTigerGirl.SoundLocation = PathUniqueAlarmTigerGirl;
                }
            }

            // Cerberus
            PlayUniqueAlarmCerberus = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmCerberus", false);
            PathUniqueAlarmCerberus = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmCerberus", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmCerberus))
            {
                if (File.Exists(PathUniqueAlarmCerberus))
                {
                    _playerUniqueAlarmCerberus ??= new();
                    _playerUniqueAlarmCerberus.SoundLocation = PathUniqueAlarmCerberus;
                }
            }

            // Captain Ivy
            PlayUniqueAlarmCaptainIvy = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmCaptainIvy", false);
            PathUniqueAlarmCaptainIvy = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmCaptainIvy", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmCaptainIvy))
            {
                if (File.Exists(PathUniqueAlarmCaptainIvy))
                {
                    _playerUniqueAlarmIvy ??= new();
                    _playerUniqueAlarmIvy.SoundLocation = PathUniqueAlarmCaptainIvy;
                }
            }

            // Uruchi
            PlayUniqueAlarmUruchi = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmUruchi", false);
            PathUniqueAlarmUruchi = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmUruchi", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmUruchi))
            {
                if (File.Exists(PathUniqueAlarmUruchi))
                {
                    _playerUniqueAlarmUruchi ??= new();
                    _playerUniqueAlarmUruchi.SoundLocation = PathUniqueAlarmUruchi;
                }
            }

            // Isyutaru
            PlayUniqueAlarmIsyutaru = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmIsyutaru", false);
            PathUniqueAlarmIsyutaru = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmIsyutaru", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmIsyutaru))
            {
                if (File.Exists(PathUniqueAlarmIsyutaru))
                {
                    _playerUniqueAlarmIsyutaru ??= new();
                    _playerUniqueAlarmIsyutaru.SoundLocation = PathUniqueAlarmIsyutaru;
                }
            }

            // Lord Yarkan
            PlayUniqueAlarmLordYarkan = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmLordYarkan", false);
            PathUniqueAlarmLordYarkan = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmLordYarkan", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmLordYarkan))
            {
                if (File.Exists(PathUniqueAlarmLordYarkan))
                {
                    _playerUniqueAlarmLordYarkan ??= new();
                    _playerUniqueAlarmLordYarkan.SoundLocation = PathUniqueAlarmLordYarkan;
                }
            }

            // Demon Shaitan
            PlayUniqueAlarmDemonShaitan = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmDemonShaitan", false);
            PathUniqueAlarmDemonShaitan = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmDemonShaitan", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmDemonShaitan))
            {
                if (File.Exists(PathUniqueAlarmDemonShaitan))
                {
                    _playerUniqueAlarmDemonShaitan ??= new();
                    _playerUniqueAlarmDemonShaitan.SoundLocation = PathUniqueAlarmDemonShaitan;
                }
            }

            // General unique alarm
            PlayUniqueAlarmGeneral = PlayerConfig.Get("TNBot.Sounds.PlayUniqueAlarmGeneral", false);
            PathUniqueAlarmGeneral = PlayerConfig.Get("TNBot.Sounds.PathUniqueAlarmGeneral", string.Empty);
            if (false == string.IsNullOrWhiteSpace(PathUniqueAlarmGeneral))
            {
                if (File.Exists(PathUniqueAlarmGeneral))
                {
                    _playerUniqueAlarmGeneral ??= new();
                    _playerUniqueAlarmGeneral.SoundLocation = PathUniqueAlarmGeneral;
                }
            }

            string regTmp = PlayerConfig.Get("TNBot.Sounds.RegexUniqueAlarmGeneral", string.Empty);
            try
            {
                if (false == string.IsNullOrWhiteSpace(regTmp))
                {
                    RegexUniqueAlarmGeneral = new Regex(regTmp);
                }
                else
                {
                    RegexUniqueAlarmGeneral = new Regex("^.*$");
                }
            }
            catch
            {
                RegexUniqueAlarmGeneral = new Regex("^.*$");
            }
        }
    }
}
