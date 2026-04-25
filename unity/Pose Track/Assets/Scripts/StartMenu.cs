using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public class StartMenu : MonoBehaviour
{

  [SerializeField] private Button startBtn;
  private void Start()
  {
    Cursor.lockState = CursorLockMode.None;
    Cursor.visible = true;
    startBtn.onClick.AddListener(() =>
    {
      SceneManager.LoadScene("Sandbox");
    });
  }
}
